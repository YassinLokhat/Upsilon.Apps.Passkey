using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>Runs every marshalled call inline and reports "not on the UI thread".</summary>
   internal sealed class InlineUiDispatcher : IUiDispatcher
   {
      public bool OnUiThread { get; set; }

      public void Post(Action action) => action();

      public void Send(Action action) => action();

      public T Send<T>(Func<T> func) => func();

      public bool CheckAccess() => OnUiThread;
   }

   internal sealed class FakeDialogService : IDialogService
   {
      public DialogResult ConfirmAnswer { get; set; } = DialogResult.Cancel;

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
         return Task.FromResult(ConfirmAnswer);
      }

      public List<string> Infos { get; } = [];

      public Task InfoAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         Infos.Add(text);
         return Task.CompletedTask;
      }

      public List<string> Warnings { get; } = [];

      public Task WarnAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         Warnings.Add(text);
         return Task.CompletedTask;
      }

      public string? LastError { get; private set; }

      public Task ErrorAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         LastError = text;
         return Task.CompletedTask;
      }

      public string? BrowseFolderAnswer { get; set; }

      public Task<string?> PickBrowseFolderAsync(string title, string defaultPath, CancellationToken cancellationToken = default) => Task.FromResult(BrowseFolderAnswer);

      public string? OpenFileAnswer { get; set; }

      /// <summary>The filter passed to the last <see cref="PickOpenFileAsync"/> call.</summary>
      public string? LastOpenFilter { get; private set; }

      public Task<string?> PickOpenFileAsync(string filter, string title, CancellationToken cancellationToken = default)
      {
         LastOpenFilter = filter;
         return Task.FromResult(OpenFileAnswer);
      }

      public string? SaveFileAnswer { get; set; }

      /// <summary>The filter passed to the last <see cref="PickSaveFileAsync"/> call.</summary>
      public string? LastSaveFilter { get; private set; }

      public Task<string?> PickSaveFileAsync(string filter, string title, string? defaultFileName = null, string? initialDirectory = null, CancellationToken cancellationToken = default)
      {
         LastSaveFilter = filter;
         return Task.FromResult(SaveFileAnswer);
      }

      public List<object> ShownRequests { get; } = [];

      /// <summary>Result returned for the next requests, keyed by request type.</summary>
      public Dictionary<Type, object?> ViewResults { get; } = [];

      public Task<TResult?> ShowAsync<TResult>(IViewRequest<TResult> request, CancellationToken cancellationToken = default)
      {
         ShownRequests.Add(request);
         return Task.FromResult(ViewResults.TryGetValue(request.GetType(), out object? result) ? (TResult?)result : default);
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

   internal sealed class FakeClipboardService : IClipboardService
   {
      public event EventHandler<ClipboardSecretCopiedEventArgs>? SecretCopied;

      public List<string> Texts { get; } = [];

      public string? LastText => Texts.LastOrDefault();

      /// <summary>
      /// Auto-clear delay of the last copy: <see langword="null"/> when it is
      /// never cleared (a delay of 0 seconds or less, as in the WPF clipboard).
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

      public Task<int> RemoveAllOccurrenceAsync(IEnumerable<string> removeList, CancellationToken cancellationToken = default)
         => Task.FromResult(0);

      public void ClearIfStillOwned()
      {
      }
   }
}
