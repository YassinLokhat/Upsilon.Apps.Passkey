using System.Collections.Concurrent;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>Runs every marshalled call inline and reports "not on the UI thread".</summary>
   internal sealed class InlineUiDispatcher : IUiDispatcher
   {
      public bool OnUiThread { get; set; }

      /// <summary>
      /// Runs before each call that waits for a result, as what the UI thread was
      /// doing when it came in.
      /// </summary>
      public Action? Sending { get; set; }

      public void Post(Action action) => action();

      public void Send(Action action) => action();

      public T Send<T>(Func<T> func)
      {
         Sending?.Invoke();
         return func();
      }

      public bool CheckAccess() => OnUiThread;
   }

   /// <summary>
   /// A UI thread busy elsewhere: posted calls wait in a queue until
   /// <see cref="RunPending"/>, and callers are "not on the UI thread".
   /// </summary>
   internal sealed class QueuedUiDispatcher : IUiDispatcher
   {
      // Posted to from the alerts scan's worker thread too.
      private readonly ConcurrentQueue<Action> _pending = new();

      public void Post(Action action) => _pending.Enqueue(action);

      public void Send(Action action) => action();

      public T Send<T>(Func<T> func) => func();

      public bool CheckAccess() => false;

      /// <summary>Runs the queued calls in order, those they post included.</summary>
      public void RunPending()
      {
         while (_pending.TryDequeue(out Action? action))
         {
            action();
         }
      }
   }

   /// <summary>
   /// The UI thread as <c>await</c> sees it: what goes on there waits for <see cref="RunPosted"/>.
   /// </summary>
   internal sealed class QueuedSynchronizationContext : SynchronizationContext
   {
      private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = [];

      public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue((d, state));

      /// <summary>Runs <paramref name="action"/> as if on this thread, up to its first <c>await</c>.</summary>
      public void Run(Action action)
      {
         SynchronizationContext? former = Current;
         SetSynchronizationContext(this);
         try
         {
            action();
         }
         finally
         {
            SetSynchronizationContext(former);
         }
      }

      public void RunPosted()
      {
         while (_posted.TryDequeue(out (SendOrPostCallback Callback, object? State) posted))
         {
            posted.Callback(posted.State);
         }
      }
   }

   internal sealed class FakeDialogService : IDialogService
   {
      // What the user types when credentials are asked again: those of their vault, or the new ones.
      private string[] _knownCredentials = [];
      private string[] _newCredentials = [];

      public DialogResult ConfirmAnswer { get; set; } = DialogResult.Cancel;

      /// <summary>
      /// The answer of <see cref="ConfirmAsync"/> instead of <see cref="ConfirmAnswer"/>, for a
      /// host whose prompt stays up even once its token is cancelled.
      /// </summary>
      public Task<DialogResult>? PendingAnswer { get; set; }

      public int ConfirmCount { get; private set; }

      /// <summary>Runs inside <see cref="ConfirmAsync"/>, before the answer is returned.</summary>
      public Action? Confirming { get; set; }

      /// <summary>The token passed to the last <see cref="ConfirmAsync"/> call.</summary>
      public CancellationToken LastConfirmToken { get; private set; }

      public Task<DialogResult> ConfirmAsync(string text, string title, DialogButtons buttons = DialogButtons.YesNo, DialogIcon icon = DialogIcon.Question, CancellationToken cancellationToken = default)
      {
         ConfirmCount++;
         LastConfirmToken = cancellationToken;
         Confirming?.Invoke();
         return PendingAnswer ?? Task.FromResult(ConfirmAnswer);
      }

      public List<string> Infos { get; } = [];

      /// <summary>Runs inside <see cref="InfoAsync"/>, while the message would be shown.</summary>
      public Action? Informing { get; set; }

      public Task InfoAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         Infos.Add(text);
         Informing?.Invoke();
         return Task.CompletedTask;
      }

      public List<string> Warnings { get; } = [];

      /// <summary>Runs inside <see cref="WarnAsync"/>, while the warning would be shown.</summary>
      public Action? Warning { get; set; }

      public Task WarnAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         Warnings.Add(text);
         Warning?.Invoke();
         return Task.CompletedTask;
      }

      public string? LastError { get; private set; }

      public List<string> Errors { get; } = [];

      /// <summary>The time an error stays on screen; without it, it is closed at once.</summary>
      public Func<Task>? ShowingError { get; set; }

      public Task ErrorAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         LastError = text;
         Errors.Add(text);
         return ShowingError?.Invoke() ?? Task.CompletedTask;
      }

      public string? BrowseFolderAnswer { get; set; }

      public Task<string?> PickBrowseFolderAsync(string title, string defaultPath, CancellationToken cancellationToken = default)
      {
         Picking?.Invoke();
         return Task.FromResult(BrowseFolderAnswer);
      }

      /// <summary>
      /// Runs inside <see cref="PickBrowseFolderAsync"/>, <see cref="PickOpenFileAsync"/> and
      /// <see cref="PickSaveFileAsync"/>, while the picker would be open.
      /// </summary>
      public Action? Picking { get; set; }

      public string? OpenFileAnswer { get; set; }

      /// <summary>The filter passed to the last <see cref="PickOpenFileAsync"/> call.</summary>
      public string? LastOpenFilter { get; private set; }

      public Task<string?> PickOpenFileAsync(string filter, string title, CancellationToken cancellationToken = default)
      {
         LastOpenFilter = filter;
         Picking?.Invoke();
         return Task.FromResult(OpenFileAnswer);
      }

      public string? SaveFileAnswer { get; set; }

      /// <summary>The filter passed to the last <see cref="PickSaveFileAsync"/> call.</summary>
      public string? LastSaveFilter { get; private set; }

      public Task<string?> PickSaveFileAsync(string filter, string title, string? defaultFileName = null, string? initialDirectory = null, CancellationToken cancellationToken = default)
      {
         LastSaveFilter = filter;
         Picking?.Invoke();
         return Task.FromResult(SaveFileAnswer);
      }

      public List<object> ShownRequests { get; } = [];

      /// <summary>
      /// Runs inside <see cref="ShowAsync"/> with the request, while the view
      /// would be open, before its result is returned.
      /// </summary>
      public Action<object>? Showing { get; set; }

      /// <summary>Result returned for the next requests, keyed by request type.</summary>
      public Dictionary<Type, object?> ViewResults { get; } = [];

      /// <summary>Views stay open for good, even once their token is cancelled.</summary>
      public bool LeavesViewsOpen { get; set; }

      /// <summary>
      /// From now on, credentials asked again are typed, by a user who knows them: those of the
      /// vault open now, or the new ones, which differ by <paramref name="newUsername"/> and
      /// <paramref name="newPasskeys"/> when given. Until then, nothing is typed.
      /// </summary>
      public void KnowCredentials(string? newUsername = null, params string[] newPasskeys)
      {
         IUser? user = AppServices.Session.Database?.User;
         _knownCredentials = user is null ? [] : [user.Username, .. user.Passkeys];
         _newCredentials = [newUsername ?? user?.Username ?? string.Empty, .. newPasskeys.Length != 0 ? newPasskeys : _knownCredentials.Skip(1)];
      }

      public Task<TResult?> ShowAsync<TResult>(IViewRequest<TResult> request, CancellationToken cancellationToken = default)
      {
         if (cancellationToken.IsCancellationRequested)
         {
            return Task.FromResult<TResult?>(default);
         }

         ShownRequests.Add(request);
         Showing?.Invoke(request);
         if (request is ConfirmCredentialsRequest credentials)
         {
            _type(credentials.ViewModel);
         }

         return LeavesViewsOpen
            ? new TaskCompletionSource<TResult?>().Task
            : Task.FromResult(ViewResults.TryGetValue(request.GetType(), out object? result) ? (TResult?)result : default);
      }

      private void _type(CredentialsConfirmationViewModel question)
      {
         string[] credentials = question.IsNew ? _newCredentials : _knownCredentials;
         if (credentials.Length == 0)
         {
            return;
         }

         _ = question.SubmitUsername(credentials[0]);
         foreach (string passkey in credentials[1..])
         {
            _ = question.SubmitPasskey(new FakeSecretInput { Value = passkey });
         }
      }
   }

   /// <summary>Secret input control (PasswordBox, Entry) that counts what reads, writes and clears it.</summary>
   internal sealed class FakeSecretInput : ISecretInput
   {
      public string Value { get; set; } = string.Empty;

      public int ReadCount { get; private set; }

      public int WriteCount { get; private set; }

      public int ClearCount { get; private set; }

      /// <summary>Runs on each read, before the value is returned.</summary>
      public Action? OnRead { get; set; }

      public string Read()
      {
         ReadCount++;
         OnRead?.Invoke();
         return Value;
      }

      public void Write(string secret)
      {
         WriteCount++;
         Value = secret;
      }

      public void Clear()
      {
         ClearCount++;
         Value = string.Empty;
      }
   }

   /// <summary>Manual timer: <see cref="Fire"/> raises one tick, whatever the state.</summary>
   internal sealed class FakeTimer : IUiTimer
   {
      public TimeSpan Interval { get; set; }
      public bool IsRunning { get; private set; }
      public bool IsDisposed { get; private set; }

      public event EventHandler? Tick;

      public void Fire() => Tick?.Invoke(this, EventArgs.Empty);

      public void Start() => IsRunning = true;

      public void StopTimer() => IsRunning = false;

      public void Dispose() => IsDisposed = true;
   }

   internal sealed class FakeTimerFactory : IUiTimerFactory
   {
      public FakeTimer? Last { get; private set; }

      public List<FakeTimer> Created { get; } = [];

      public IUiTimer Create()
      {
         Last = new FakeTimer();
         Created.Add(Last);
         return Last;
      }
   }

   internal sealed class FakeAppPaths(string defaultDatabaseDirectory) : IAppPaths
   {
      public string ConfigDirectory => defaultDatabaseDirectory;

      public string ConfigFilePath => Path.Join(defaultDatabaseDirectory, "config.json");

      public string DefaultDatabaseDirectory { get; } = defaultDatabaseDirectory;

      public string LogDirectory => defaultDatabaseDirectory;

      public string? OfflineLeakFilterPath { get; init; }

      public string CacheDirectory => defaultDatabaseDirectory;
   }

   /// <summary>Path vaults, with <paramref name="interrupt"/> run before each one is opened or created.</summary>
   internal sealed class InterruptingVaultSourceFactory(Action interrupt) : IVaultSourceFactory
   {
      private readonly PathVaultSourceFactory _inner = new();

      public string Locate(string folder, string fileName) => _inner.Locate(folder, fileName);

      public Task<string> GetFolderLabelAsync(string folder, CancellationToken cancellationToken = default)
         => _inner.GetFolderLabelAsync(folder, cancellationToken);

      public Task<bool> ExistsAsync(string location, CancellationToken cancellationToken = default)
         => _inner.ExistsAsync(location, cancellationToken);

      public Task<IVaultSource> OpenAsync(string location, CancellationToken cancellationToken = default)
      {
         interrupt();
         return _inner.OpenAsync(location, cancellationToken);
      }

      public Task<IVaultSource> CreateAsync(string location, CancellationToken cancellationToken = default)
      {
         interrupt();
         return _inner.CreateAsync(location, cancellationToken);
      }
   }

   /// <summary>Keeps each message with its level, from any thread.</summary>
   internal sealed class RecordingLog : IAppLog
   {
      private readonly List<string> _messages = [];

      public IReadOnlyList<string> Messages
      {
         get
         {
            lock (_messages)
            {
               return [.. _messages];
            }
         }
      }

      public void Info(string message) => _add("INFO " + message);

      public void Warn(string message) => _add("WARN " + message);

      public void Error(string message) => _add("ERROR " + message);

      private void _add(string message)
      {
         lock (_messages)
         {
            _messages.Add(message);
         }
      }
   }

   internal sealed class FakeClipboardService : IClipboardService
   {
      public event EventHandler<ClipboardSecretCopiedEventArgs>? SecretCopied;

      /// <summary>Never raised: nothing copied here waits for a clear.</summary>
      public event EventHandler? PendingClearChanged
      {
         add { }
         remove { }
      }

      public PendingClipboardClear? PendingClear => null;

      public List<string> Texts { get; } = [];

      public string? LastText => Texts.LastOrDefault();

      /// <summary>
      /// Auto-clear delay of the last copy: <see langword="null"/> when it is
      /// never cleared (a delay of 0 seconds or less, as in the real service).
      /// </summary>
      public TimeSpan? LastAutoClearAfter { get; private set; }

      public void RaiseSecretCopied(string text) => SecretCopied?.Invoke(this, new ClipboardSecretCopiedEventArgs(text));

      public void SetText(string text, TimeSpan? autoClearAfter = null)
      {
         Texts.Add(text);
         LastAutoClearAfter = autoClearAfter;
      }

      public void SetText(string text, int autoClearAfter)
         => SetText(text, autoClearAfter > 0 ? TimeSpan.FromSeconds(autoClearAfter) : null);

      /// <summary>Another program holds the clipboard: <see cref="TrySetText"/> writes nothing.</summary>
      public bool IsHeld { get; set; }

      public bool TrySetText(string text, int autoClearAfter)
      {
         if (IsHeld)
         {
            return false;
         }

         SetText(text, autoClearAfter);
         return true;
      }

      public Task<int> RemoveAllOccurrenceAsync(IEnumerable<string> removeList, CancellationToken cancellationToken = default)
         => Task.FromResult(0);

      /// <summary>How often the owned content was asked to be cleared.</summary>
      public int ClearCount { get; private set; }

      /// <summary>Runs inside <see cref="ClearIfStillOwned"/>, once counted.</summary>
      public Action? Clearing { get; set; }

      public void ClearIfStillOwned()
      {
         ClearCount++;
         Clearing?.Invoke();
      }

      public void ClearBeforeExit() => ClearIfStillOwned();

      /// <summary>How often the content was asked to be cleared if it was due.</summary>
      public int ClearIfDueCount { get; private set; }

      public void ClearIfDue() => ClearIfDueCount++;
   }
}
