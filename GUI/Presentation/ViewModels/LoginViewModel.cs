using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels
{
   /// <summary>
   /// Progressive login of the WPF and MAUI login screens, without binding passkeys
   /// to the ViewModel: an explicitly picked vault wins over the default directory,
   /// then username, then each passkey in order (no rollback). An idle countdown
   /// clears typed credentials and any half-open session.
   /// Hosts pass their passkey control as an <see cref="ISecretInput"/> to
   /// <see cref="SubmitPasskeyAsync"/>, which reads it once and clears it before Core runs.
   /// Must be driven from the UI thread.
   /// </summary>
   internal sealed class LoginViewModel : ObservableObject, ILanguageRefreshable, IDisposable
   {
      private IDatabase? _database;
      private IUser? _user;
      private bool _isBusy;
      private string? _pickedVault;
      private string _pickedVaultName = string.Empty;
      private string _statusMessage = string.Empty;

      // What a session left to tell. It comes back after each reset, since the end of a
      // session resets the login, until the user goes on with a username.
      private string _notice = string.Empty;
      private readonly ISessionService _session;
      private readonly AppBackground? _background;
      private readonly LoginIdleTimer _idleTimer;
      private bool _disposed;
      private bool _vaultOperationRunning;
      private bool _resetPending;

      // Closes the question about the autosave, which holds the login, when the user leaves.
      private CancellationTokenSource? _question;

      public LoginViewModel()
      {
         _session = AppServices.Session;
         _session.WriteBackCompleted += _onWriteBackCompleted;
         _background = AppServices.Background;
         _background?.Leaving += _onLeaving;
         _background?.LockFailed += _onLockFailed;
         _idleTimer = new LoginIdleTimer(AppServices.Timers);
         _idleTimer.Changed += (_, _) => OnPropertyChanged(nameof(Title));
         _idleTimer.Elapsed += _onIdleTimeout;
         OpenVaultCommand = new AsyncRelayCommand(_pickVaultAsync, () => MenusEnabled);
         NewUserCommand = new AsyncRelayCommand(() => _showToolAsync(new UserSettingsRequest()), () => MenusEnabled);
         AppSettingsCommand = new AsyncRelayCommand(() => _showToolAsync(new AppSettingsRequest()), () => MenusEnabled);
         GeneratePasswordCommand = new AsyncRelayCommand(() => _showToolAsync(new GeneratePasswordRequest()), () => MenusEnabled);

         if (AppServices.FolderVaults is { StartReport: { } report } vaults)
         {
            _ = _tellUnsentAsync(vaults, report);
         }
      }

      /// <summary>Picks a vault file through <see cref="IDialogService.PickOpenFileAsync"/> (desktop hosts).</summary>
      public AsyncRelayCommand OpenVaultCommand { get; }

      public AsyncRelayCommand NewUserCommand { get; }

      public AsyncRelayCommand AppSettingsCommand { get; }

      public AsyncRelayCommand GeneratePasswordCommand { get; }

      /// <summary>
      /// Menus and shortcuts stay off while an open or a login runs and during the
      /// passkey prompt, so a half-open session cannot race "New user" or "Open".
      /// </summary>
      public bool MenusEnabled => IsIdle && !DatabaseOpened;

      /// <summary>App title, followed by the idle reset countdown while it runs.</summary>
      public string Title => _idleTimer.AppendCountdown(AppServices.Info.Title);

      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;
         _question?.Cancel();
         _session.WriteBackCompleted -= _onWriteBackCompleted;
         _background?.Leaving -= _onLeaving;
         _background?.LockFailed -= _onLockFailed;
         _idleTimer.Dispose();
         LoggedIn = null;
         SessionEnded = null;
         IdleTimeoutElapsed = null;
         CredentialsReset = null;
         ErrorReported = null;
      }

      /// <summary>
      /// Raised on the UI thread once the last passkey unlocked the vault, while
      /// <see cref="SubmitPasskeyAsync"/> still runs: the vault is shown after it
      /// returned (<see cref="ShellCoordinator.ShowVaultAsync"/>), never from here.
      /// </summary>
      public event EventHandler? LoggedIn;

      /// <summary>
      /// Raised by <see cref="Reset"/> (Open, idle timeout, a corrupted vault, the
      /// host's own reset); the host clears its credential controls.
      /// </summary>
      public event EventHandler? CredentialsReset;

      /// <summary>
      /// Raised with each failure also shown in <see cref="StatusMessage"/>, for hosts
      /// that report failures in a dialog.
      /// </summary>
      public event EventHandler<LoginErrorEventArgs>? ErrorReported;

      /// <summary>Raised on the UI thread after the session closed (logout, timeout, reset).</summary>
      public event EventHandler<LogoutEventArgs>? SessionEnded;

      /// <summary>
      /// Raised after the idle countdown reset the login; the host clears the
      /// credential control.
      /// </summary>
      public event EventHandler? IdleTimeoutElapsed;

      public bool DatabaseOpened => _database is not null;

      public bool IsLoggedIn => _user is not null;

      public bool IsBusy
      {
         get => _isBusy;
         private set
         {
            if (SetProperty(ref _isBusy, value))
            {
               OnPropertyChanged(nameof(IsIdle));
               _raiseMenusEnabled();
            }
         }
      }

      public bool IsIdle => !_isBusy;

      private bool _isWaitingForUsername => IsIdle && !DatabaseOpened;

      public string StatusMessage
      {
         get => _statusMessage;
         private set => _ = SetProperty(ref _statusMessage, value);
      }

      public string SelectedVaultName
      {
         get => _pickedVaultName;
         private set
         {
            if (SetProperty(ref _pickedVaultName, value))
            {
               OnPropertyChanged(nameof(HasSelectedVault));
               OnPropertyChanged(nameof(SelectedVaultLabel));
            }
         }
      }

      public bool HasSelectedVault => _pickedVaultName.Length != 0;

      public string SelectedVaultLabel
         => HasSelectedVault ? Strings.Format(nameof(Strings.Login_SelectedVault), _pickedVaultName) : string.Empty;

      public string CredentialsLabel
         => DatabaseOpened ? Strings.Label_Password : Strings.Label_Username;

      /// <summary>File name of the picked or half-open vault; empty when none.</summary>
      public string VaultFileName
      {
         get;
         private set => SetProperty(ref field, value, [nameof(DatabaseLabel)]);
      } = string.Empty;

      public string DatabaseLabel => VaultFileName.Length != 0
         ? Strings.Format(nameof(Strings.Msg_DatabaseLabel), VaultFileName)
         : Strings.Msg_NoDatabaseLoaded;

      /// <summary>Re-reads culture-dependent labels after <see cref="LocalizationService.LanguageChanged"/>.</summary>
      public void OnLanguageChanged()
      {
         OnPropertyChanged(nameof(CredentialsLabel));
         OnPropertyChanged(nameof(SelectedVaultLabel));
         OnPropertyChanged(nameof(DatabaseLabel));
         OnPropertyChanged(nameof(Title));
      }

      /// <summary>
      /// Call when the credential control's text changes: restarts the idle
      /// countdown while something is typed or a vault is half-open.
      /// </summary>
      public void NotifyCredentialInput(bool hasText)
      {
         if (IsBusy || IsLoggedIn || (!hasText && !DatabaseOpened))
         {
            return;
         }

         _idleTimer.Restart();
      }

      /// <summary>
      /// Applies <see cref="LoginCommandLine"/> arguments: selects the vault, then
      /// submits the username so the passkey prompt is shown.
      /// </summary>
      public async Task ApplyCommandLineAsync(IReadOnlyList<string> args)
      {
         (string? vaultPath, string? username) = LoginCommandLine.Parse(args);
         if (vaultPath is not null)
         {
            SelectVault(vaultPath, Path.GetFileName(vaultPath));
         }

         if (!string.IsNullOrWhiteSpace(username))
         {
            await SubmitUsernameAsync(username).ConfigureAwait(true);
         }
      }

      public IDatabase? Database => _database;

      public IUser? User => _user;

      /// <summary>
      /// Remembers an explicitly picked vault: a path, or an address of
      /// <see cref="IVaultSourceFactory.Locate"/>.
      /// The next username is opened against it instead of the default directory.
      /// </summary>
      public void SelectVault(string location, string displayName)
      {
         ArgumentException.ThrowIfNullOrWhiteSpace(location);
         if (IsBusy)
         {
            return;
         }

         Reset();
         _pickedVault = location;
         SelectedVaultName = displayName;
         VaultFileName = displayName;
         StatusMessage = Strings.Login_EnterVaultUsername;
      }

      public async Task SubmitUsernameAsync(string username, CancellationToken cancellationToken = default)
      {
         username = CredentialRules.NormalizeUsername(username);
         if (IsBusy
             || DatabaseOpened
             || username.Length == 0)
         {
            return;
         }

         _idleTimer.Stop();
         _notice = string.Empty;

         if (AppServices.DefaultVaultDirectory is not { } vaultDirectory
             || AppServices.VaultSources is null
             || AppServices.Clipboard is null)
         {
            _reportError(Strings.Title_Error, Strings.Login_HostNotConfigured);
            return;
         }

         string location = _pickedVault
            ?? Path.GetFullPath(Path.Join(vaultDirectory, AppServices.Cryptography.GetHash(username) + ".pku"));

         if (_pickedVault is null
             && !File.Exists(location))
         {
            _reportError(Strings.Title_Error, Strings.Format(
               nameof(Strings.Login_NoVaultForUsername),
               vaultDirectory,
               Strings.Login_OpenVault));
            return;
         }

         IsBusy = true;
         _vaultOperationRunning = true;
         StatusMessage = Strings.Login_Opening;
         IDatabase? database = null;
         IVaultSource? source = null;
         try
         {
            source = await AppServices.VaultSources.OpenAsync(location, cancellationToken).ConfigureAwait(true);
            IVaultSource opened = source;
            VaultCheckoutResult checkout = await AppServices.Session
               .RunSourceOperationAsync(() => opened.CheckoutAsync(cancellationToken))
               .ConfigureAwait(true);

            database = await Core.Models.Database.OpenAsync(
               AppServices.Cryptography,
               AppServices.Serialization,
               AppServices.PasswordFactory,
               AppServices.Clipboard,
               AppServices.SecretProtector,
               source.WorkingPath,
               username,
               cancellationToken).ConfigureAwait(true);

            // The host closed, or the user left, while the vault was opening: never publish it.
            // Nobody was told of changes that are lost, so the next opening tells it.
            if (_disposed || _resetPending)
            {
               database.Close();
               return;
            }

            database.AutoSaveDetected += _onAutoSaveDetected;
            AppServices.Session.TrackVaultSource(database, source);
            source = null;
            database.DatabaseClosed += _onDatabaseClosed;
            _database = database;

            OnPropertyChanged(nameof(DatabaseOpened));
            OnPropertyChanged(nameof(CredentialsLabel));
            _raiseMenusEnabled();
            if (_pickedVault is null)
            {
               VaultFileName = Path.GetFileName(location);
            }

            StatusMessage = checkout switch
            {
               VaultCheckoutResult.RecoveredLocalChanges => $"{Strings.Login_RecoveredLocalChanges} {Strings.Login_EnterPasskeys}",
               VaultCheckoutResult.StaleCopyKeptAsConflict =>
                  $"{Strings.Format(nameof(Strings.Login_StaleCopyKeptAsConflict), opened.ConflictLabel)} {Strings.Login_EnterPasskeys}",
               VaultCheckoutResult.LocalChangesLost =>
                  $"{WriteBackText.Describe(VaultWriteBackResult.WorkingCopyDamaged, opened.ConflictLabel)} {Strings.Login_EnterPasskeys}",
               _ => Strings.Login_EnterPasskeys,
            };
         }
         catch (InsufficientKdfParametersException ex)
         {
            AppServices.Log.Warn($"Failed to open database: {ErrorText.ForLog(ex)}");
            _reportOpenFailure(Strings.Title_InsufficientKdf, Strings.Msg_InsufficientKdf, source);
         }
         catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or InvalidOperationException
            or CorruptedSourceException
            or NullValueException)
         {
            AppServices.Log.Warn($"Failed to open database: {ErrorText.ForLog(ex)}");
            if (ex is CorruptedSourceException && source?.ConflictLabel is { } completeCopy)
            {
               // The vault is damaged, but an interrupted session had left a complete copy of it.
               _reportError(Strings.Title_Error, WriteBackText.Describe(VaultWriteBackResult.SourceDamaged, completeCopy));
            }
            else
            {
               _reportOpenFailure(Strings.Title_Error, Strings.Format(nameof(Strings.Login_OpenFailed), ErrorText.Describe(ex)), source);
            }
         }
         finally
         {
            // Not handed to the session (the open failed, or the user left): release it now,
            // with its working copy.
            if (source is not null)
            {
               _ = await AppServices.Session.RunSourceOperationAsync(async () =>
               {
                  await source.DisposeAsync().ConfigureAwait(false);
                  return true;
               }).ConfigureAwait(true);
            }

            _vaultOperationRunning = false;
            IsBusy = false;
            if (_resetPending)
            {
               _resetNow();
            }
         }

         if (DatabaseOpened)
         {
            _idleTimer.Restart();
         }
      }

      /// <summary>
      /// Submits the next passkey: <paramref name="input"/> is read once and cleared
      /// before anything else runs, even when the passkey cannot be used. While a
      /// call runs (<see cref="IsBusy"/>), the input is left alone.
      /// </summary>
      /// <returns><see langword="true"/> once the last passkey unlocked the vault.</returns>
      public Task<bool> SubmitPasskeyAsync(ISecretInput input, CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(input);

         if (IsBusy)
         {
            return Task.FromResult(false);
         }

         string passkey;
         try
         {
            passkey = input.Read();
         }
         finally
         {
            input.Clear();
         }

         return _submitPasskeyAsync(passkey, cancellationToken);
      }

      private async Task<bool> _submitPasskeyAsync(string passkey, CancellationToken cancellationToken)
      {
         IDatabase? database = _database;
         if (IsLoggedIn
             || database is null
             || string.IsNullOrEmpty(passkey))
         {
            return false;
         }

         _idleTimer.Stop();
         IsBusy = true;
         _vaultOperationRunning = true;
         StatusMessage = Strings.Login_CheckingPasskey;
         try
         {
            _user = await database.LoginAsync(passkey, cancellationToken).ConfigureAwait(true);
         }
         catch (CorruptedSourceException ex)
         {
            AppServices.Log.Warn($"Database corrupted during login: {ErrorText.ForLog(ex)}");
            _resetNow();
            _reportError(Strings.Title_CorruptedDatabase, Strings.Msg_CorruptedDatabase);
            return false;
         }
         catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or NullValueException)
         {
            AppServices.Log.Warn($"Login failed: {ErrorText.ForLog(ex)}");
            _resetNow();
            _reportError(Strings.Title_Error, Strings.Format(nameof(Strings.Login_LoginFailed), ErrorText.Describe(ex)));
            return false;
         }
         catch (Exception ex)
         {
            // Core may have unlocked the vault before it failed. Logged first: closing
            // the vault can fail too, and would replace this failure.
            AppServices.Log.Warn($"Login failed: {ErrorText.ForLog(ex)}");
            _resetNow();
            throw;
         }
         finally
         {
            _vaultOperationRunning = false;
            IsBusy = false;
         }

         // The host closed during the login: never start the session.
         if (_disposed)
         {
            _user = null;
            database.Close();
            return false;
         }

         if (_resetPending)
         {
            _resetNow();
            return false;
         }

         OnPropertyChanged(nameof(IsLoggedIn));

         if (_user is null)
         {
            // Same soft feedback as WPF: a wrong layer is not reported (no rollback).
            StatusMessage = Strings.Login_NextPasskey;
            _idleTimer.Restart();
            return false;
         }

         StatusMessage = string.Empty;
         AppServices.Session.StartSession(database);
         LoggedIn?.Invoke(this, EventArgs.Empty);
         return true;
      }

      /// <summary>
      /// Closes any open or half-open session and clears the picked vault. While
      /// a vault opens or a passkey is checked, the reset runs once that call returns.
      /// </summary>
      public void Reset()
      {
         // Closing the database under a running OpenAsync / LoginAsync would race Core on its worker thread.
         if (_vaultOperationRunning)
         {
            _resetPending = true;
            _question?.Cancel();
            return;
         }

         _resetNow();
      }

      private void _resetNow()
      {
         _resetPending = false;
         IDatabase? database = _database;
         _clearSessionState();
         _pickedVault = null;
         SelectedVaultName = string.Empty;
         VaultFileName = string.Empty;

         try
         {
            // Close raises DatabaseClosed; the session then writes the working copy back.
            if (database is not null && ReferenceEquals(AppServices.Session.Database, database))
            {
               AppServices.Session.EndSession();
            }
            else
            {
               database?.Close();
            }
         }
         finally
         {
            StatusMessage = _notice;
            CredentialsReset?.Invoke(this, EventArgs.Empty);
         }
      }

      private void _clearSessionState()
      {
         _idleTimer.Stop();
         _database = null;
         _user = null;
         VaultFileName = _pickedVaultName;
         OnPropertyChanged(nameof(DatabaseOpened));
         OnPropertyChanged(nameof(CredentialsLabel));
         OnPropertyChanged(nameof(IsLoggedIn));
         _raiseMenusEnabled();
      }

      // The changes of an interrupted session may have just been put in a file of their own:
      // opening the vault again would not tell it.
      private void _reportOpenFailure(string title, string message, IVaultSource? source)
         => _reportError(title, source?.ConflictLabel is { } copy
            ? $"{message.TrimEnd('.')}. {Strings.Format(nameof(Strings.Login_ChangesInConflictCopy), copy)}"
            : message);

      private void _reportError(string title, string message)
      {
         StatusMessage = message;
         ErrorReported?.Invoke(this, new LoginErrorEventArgs(title, message));
      }

      private async Task _pickVaultAsync()
      {
         if (AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         _idleTimer.Stop();
         string? path = await dialogs.PickOpenFileAsync(Strings.Filter_Pku, Strings.Title_OpenDatabase).ConfigureAwait(true);
         if (!string.IsNullOrWhiteSpace(path))
         {
            SelectVault(path, Path.GetFileName(path));
         }
      }

      private void _raiseMenusEnabled()
      {
         OnPropertyChanged(nameof(MenusEnabled));
         OpenVaultCommand.RaiseCanExecuteChanged();
         NewUserCommand.RaiseCanExecuteChanged();
         AppSettingsCommand.RaiseCanExecuteChanged();
         GeneratePasswordCommand.RaiseCanExecuteChanged();
      }

      private async Task _showToolAsync<TResult>(IViewRequest<TResult> request)
      {
         _idleTimer.Stop();
         if (AppServices.Dialogs is { } dialogs)
         {
            _ = await dialogs.ShowAsync(request).ConfigureAwait(true);
         }
      }

      private void _onIdleTimeout(object? sender, EventArgs e)
      {
         if (IsBusy || IsLoggedIn)
         {
            return;
         }

         Reset();
         IdleTimeoutElapsed?.Invoke(this, EventArgs.Empty);
      }

      private void _onAutoSaveDetected(object? sender, AutoSaveDetectedEventArgs e)
      {
         // Raised by LoginAsync on a worker thread, which blocks for the answer.
         // The UI thread is awaiting (not blocking on) the login, so a synchronous
         // hop to it is safe — the same contract as the WPF Dispatcher.Invoke.
         IUiDispatcher? ui = AppServices.Ui;
         IDialogService? dialogs = AppServices.Dialogs;
         if (ui is null
             || dialogs is null
             || ui.CheckAccess())
         {
            e.MergeBehavior = AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile;
            return;
         }

         // Checked on the UI thread, where the login is reset or disposed: the user
         // then left and nobody answers. The vault closes once the login returns, and
         // the autosave waits for the next one.
         using CancellationTokenSource question = new();
         DialogResult? answer;
         try
         {
            Task<DialogResult>? prompt = ui.Send(() =>
            {
               if (_resetPending || _disposed)
               {
                  return null;
               }

               _question = question;
               return dialogs.ConfirmAsync(
                  Strings.Msg_AutosaveDetected,
                  Strings.Title_AutosaveDetected,
                  DialogButtons.YesNoCancel,
                  cancellationToken: question.Token);
            });

            answer = prompt?.GetAwaiter().GetResult();

            // The user left while it was asked: whatever it returns is not their answer.
            if (question.IsCancellationRequested)
            {
               answer = null;
            }
         }
         finally
         {
            // Cancelled on the UI thread only: from here on, nothing does.
            _ = ui.Send<CancellationTokenSource?>(() => _question = null);
         }

         e.MergeBehavior = answer switch
         {
            null => AutoSaveMergeBehavior.DontMergeAndKeepAutoSaveFile,
            DialogResult.Yes => AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile,
            DialogResult.No => AutoSaveMergeBehavior.DontMergeAndRemoveAutoSaveFile,
            _ => AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile,
         };
      }

      private void _onDatabaseClosed(object? sender, LogoutEventArgs e)
      {
         // May run on the session-timer thread (auto-logout).
         if (sender is not IDatabase database)
         {
            return;
         }

         database.DatabaseClosed -= _onDatabaseClosed;
         database.AutoSaveDetected -= _onAutoSaveDetected;

         UiThread.Post(() =>
         {
            if (ReferenceEquals(AppServices.Session.Database, database))
            {
               AppServices.Session.EndSession(closeDatabase: false);
            }

            if (ReferenceEquals(_database, database))
            {
               _clearSessionState();
            }

            SessionEnded?.Invoke(this, e);
         });
      }

      private void _onWriteBackCompleted(object? sender, VaultWriteBackEventArgs e)
      {
         if (e.Message.Length != 0)
         {
            // The last write of a session that did not close cleanly comes after that news. A
            // conflict copy is told once only: the user can leave to look at it, and come back.
            string message = _join(_notice, e.Message);
            if (_isWaitingForUsername)
            {
               _notice = message;
            }

            StatusMessage = message;
         }
      }

      // The typed text, the picked vault and a vault half open go. One that is open stays:
      // it locks on the way back, if the user was away for too long.
      private void _onLeaving(object? sender, EventArgs e)
      {
         if (!IsLoggedIn)
         {
            Reset();
         }
      }

      private void _onLockFailed(object? sender, LockFailedEventArgs e)
      {
         _notice = _join(_notice, e.Message);
         _reportError(Strings.Title_Error, _notice);
      }

      // Nobody waits for it: a failure is logged here.
      private async Task _tellUnsentAsync(FolderVaults vaults, Task<UnsentReport> report)
      {
         string news = string.Empty;
         string left = string.Empty;
         try
         {
            UnsentReport unsent = await report.ConfigureAwait(false);
            news = _join(unsent.News);
            left = _join(unsent.Left.Select(static vault => Strings.Format(nameof(Strings.Login_Unsent), vault.FolderName, vault.Reason)));
         }
         catch (Exception ex) when (_logUnsentFailure(ex))
         {
            // Logged by the filter. The report is consumed below all the same.
         }

         UiThread.Post(() =>
         {
            if (_disposed || !vaults.TryConsumeStartReport(report))
            {
               return;
            }

            // A vault that opens meanwhile sends what was left: the next start looks again.
            if (!_isWaitingForUsername)
            {
               _notice = _join(_notice, news);
               return;
            }

            _notice = _join(_notice, news, left);
            if (_notice.Length != 0)
            {
               StatusMessage = _notice;
            }
         });
      }

      private static bool _logUnsentFailure(Exception exception)
      {
         AppServices.Log.Warn($"The changes of an earlier run could not be looked for: {ErrorText.ForLog(exception)}");
         return true;
      }

      private static string _join(params IEnumerable<string> messages)
         => string.Join(' ', messages.Where(static message => message.Length != 0).Distinct(StringComparer.Ordinal));
   }
}
