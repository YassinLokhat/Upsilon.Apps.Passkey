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

      // The last vault unlocked here, and why its last write failed. Core can close it from
      // its timer, right before the vault's view closes: both are read and written at once.
      private volatile IDatabase? _unlocked;
      private volatile Exception? _closeFailure;

      // The same for the last vault that closed, even once it was told.
      private volatile bool _isCloseFailed;

      // The vault was locked, but the clipboard may still hold what was copied from it.
      private bool _isClipboardInDoubt;

      // From the last passkey until the host shows the login again.
      private bool _isVaultShown;

      // The folder is still receiving the vault that just closed.
      private Task? _lastWrite;
      private bool _isLastWriteShown;

      // The folder whose name is shown, or asked for.
      private string? _namedFolder;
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
         _background?.ClipboardNotCleared += _onClipboardNotCleared;
         _idleTimer = new LoginIdleTimer(AppServices.Timers);
         _idleTimer.Changed += (_, _) => OnPropertyChanged(nameof(Title));
         _idleTimer.Elapsed += _onIdleTimeout;
         OpenVaultCommand = new AsyncRelayCommand(_pickVaultAsync, () => MenusEnabled);
         NewUserCommand = new AsyncRelayCommand(() => _showToolAsync(new UserSettingsRequest()), () => MenusEnabled);
         AppSettingsCommand = new AsyncRelayCommand(() => _showToolAsync(new AppSettingsRequest()), () => MenusEnabled);
         GeneratePasswordCommand = new AsyncRelayCommand(() => _showToolAsync(new GeneratePasswordRequest()), () => MenusEnabled);
         ChooseVaultFolderCommand = new AsyncRelayCommand(_chooseVaultFolderAsync, () => MenusEnabled && UsesVaultFolder);

         if (_folders is { } folders)
         {
            Unsent = new UnsentVaultsViewModel(folders);
            Unsent.VaultFolderChanged += (_, _) => _ = _showVaultFolderAsync();
            _ = _showVaultFolderAsync();
         }
      }

      /// <summary>
      /// Picks a vault: a file (<see cref="IDialogService.PickOpenFileAsync"/>), or one of a
      /// folder of the user (<see cref="PickVaultRequest"/>).
      /// </summary>
      public AsyncRelayCommand OpenVaultCommand { get; }

      public AsyncRelayCommand NewUserCommand { get; }

      public AsyncRelayCommand AppSettingsCommand { get; }

      public AsyncRelayCommand GeneratePasswordCommand { get; }

      /// <summary>
      /// Picks the folder where the vaults are looked up from now on. Only for hosts that keep
      /// them in one (<see cref="UsesVaultFolder"/>).
      /// </summary>
      public AsyncRelayCommand ChooseVaultFolderCommand { get; }

      /// <summary>The host keeps the vaults in a folder that the user picked, not at a path.</summary>
      public bool UsesVaultFolder { get; } = _folders is not null;

      /// <summary>The user has not picked that folder yet: a username opens nothing before.</summary>
      public bool NeedsVaultFolder => UsesVaultFolder && AppServices.DefaultVaultDirectory is null;

      /// <summary>Name of that folder; empty until known.</summary>
      public string VaultFolderName
      {
         get;
         private set => SetProperty(ref field, value, [nameof(VaultFolderLabel)]);
      } = string.Empty;

      public string VaultFolderLabel => VaultFolderName.Length == 0
         ? string.Empty
         : Strings.Format(nameof(Strings.Label_VaultFolder), VaultFolderName);

      /// <summary>The vaults whose last changes did not reach their folder; <c>null</c> on hosts with paths.</summary>
      public UnsentVaultsViewModel? Unsent { get; }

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
         _background?.ClipboardNotCleared -= _onClipboardNotCleared;
         Unsent?.Dispose();
         _idleTimer.Dispose();
         LoggedIn = null;
         SessionEnded = null;
         IdleTimeoutElapsed = null;
         CredentialsReset = null;
         CredentialsCleared = null;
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
      /// Raised by <see cref="ClearCredentials"/>, before the vault takes the place of the
      /// login: the host clears its credential controls and leaves the focus where it is.
      /// </summary>
      public event EventHandler? CredentialsCleared;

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

      // Not while a vault is looked for: what it finds is told next, with whatever comes meanwhile.
      private bool _isWaitingForUsername => !_vaultOperationRunning && !DatabaseOpened;

      private static FolderVaults? _folders => AppServices.FolderVaults;

      public string StatusMessage
      {
         get => _statusMessage;
         private set
         {
            _isLastWriteShown = false;
            _ = SetProperty(ref _statusMessage, value);
         }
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
         OnPropertyChanged(nameof(VaultFolderLabel));
         OnPropertyChanged(nameof(Title));
         if (_isLastWriteShown)
         {
            _showNotice();
         }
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
      /// <param name="displayName">Its file name, as it is.</param>
      public void SelectVault(string location, string displayName)
      {
         ArgumentException.ThrowIfNullOrWhiteSpace(location);
         if (IsBusy)
         {
            return;
         }

         Reset();
         _pickedVault = location;
         SelectedVaultName = NameText.Show(displayName);
         VaultFileName = SelectedVaultName;

         // The list of the vaults may have covered the login when the notice came.
         StatusMessage = WriteBackText.Join(_notice, Strings.Login_EnterVaultUsername);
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
         _isClipboardInDoubt = false;
         _closeFailure = null;

         if (AppServices.VaultSources is not { } vaults
             || AppServices.Clipboard is null
             || (AppServices.DefaultVaultDirectory is null && !UsesVaultFolder))
         {
            _reportError(Strings.Title_Error, Strings.Login_HostNotConfigured);
            return;
         }

         string problem = string.Empty;
         bool isAbandoned;
         _vaultOperationRunning = true;
         try
         {
            (string? location, problem) = await _findVaultAsync(vaults, username, cancellationToken).ConfigureAwait(true);
            if (location is not null && !_isAbandoned())
            {
               await _openVaultAsync(vaults, location, username, cancellationToken).ConfigureAwait(true);
            }
         }
         finally
         {
            isAbandoned = _endVaultOperation();
         }

         if (problem.Length != 0 && !isAbandoned)
         {
            _reportError(Strings.Title_Error, problem);
         }

         if (DatabaseOpened)
         {
            _idleTimer.Restart();
         }
      }

      // The host closed, or the user left, while a vault was looked for or opened.
      private bool _isAbandoned() => _disposed || _resetPending;

      // Returns whether it was abandoned: whoever left is not told that nothing was found.
      private bool _endVaultOperation()
      {
         bool isAbandoned = _isAbandoned();
         _vaultOperationRunning = false;
         IsBusy = false;
         if (_resetPending)
         {
            _resetNow();
         }

         return isAbandoned;
      }

      /// <summary>The picked vault, else the one named after the username in the user's folder.</summary>
      /// <returns>No location when there is none, and what to tell the user.</returns>
      private async Task<(string? Location, string Problem)> _findVaultAsync(IVaultSourceFactory vaults, string username, CancellationToken cancellationToken)
      {
         if (_pickedVault is { } picked)
         {
            return (picked, string.Empty);
         }

         if (AppServices.DefaultVaultDirectory is not { } folder)
         {
            return (null, Strings.Login_ChooseFolder);
         }

         string location = vaults.Locate(folder, AppServices.Cryptography.GetHash(username) + ".pku");
         try
         {
            // A path answers at once: nothing is shown, not even that the login is busy.
            Task<bool> lookup = vaults.ExistsAsync(location, cancellationToken);
            if (!lookup.IsCompleted)
            {
               IsBusy = true;
               StatusMessage = Strings.Login_Opening;
            }

            if (await lookup.ConfigureAwait(true))
            {
               return (location, string.Empty);
            }

            string folderName = await vaults.GetFolderLabelAsync(folder, cancellationToken).ConfigureAwait(true);
            return (null, Strings.Format(nameof(Strings.Login_NoVaultForUsername), folderName, Strings.Login_OpenVault));
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
         {
            AppServices.Log.Warn($"Failed to look for a vault: {ErrorText.ForLog(ex)}");
            return (null, Strings.Format(nameof(Strings.Login_OpenFailed), ErrorText.Describe(ex)));
         }
      }

      private async Task _openVaultAsync(IVaultSourceFactory vaults, string location, string username, CancellationToken cancellationToken)
      {
         IsBusy = true;
         StatusMessage = Strings.Login_Opening;
         IDatabase? database = null;
         IVaultSource? source = null;
         try
         {
            source = await vaults.OpenAsync(location, cancellationToken).ConfigureAwait(true);
            IVaultSource opened = source;
            VaultCheckoutResult checkout = await AppServices.Session
               .RunSourceOperationAsync(() => opened.CheckoutAsync(cancellationToken))
               .ConfigureAwait(true);

            database = await Core.Models.Database.OpenAsync(
               AppServices.Cryptography,
               AppServices.Serialization,
               AppServices.PasswordFactory,
               AppServices.Clipboard ?? throw new InvalidOperationException("No clipboard service registered."),
               AppServices.SecretProtector,
               source.WorkingPath,
               username,
               cancellationToken).ConfigureAwait(true);

            // Never published then. The next opening tells the changes that are lost, but not
            // the conflict copies: they are for the user who comes back.
            string other = WriteBackText.DescribeOther(source.TakeOtherLabel());
            if (_isAbandoned())
            {
               database.CloseQuietly();
               _notice = WriteBackText.Join(
                  _notice,
                  checkout == VaultCheckoutResult.StaleCopyKeptAsConflict ? _describe(checkout, source.ConflictLabel) : string.Empty,
                  other);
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
               VaultFileName = opened.DisplayName;
            }

            // Kept until a passkey is typed: the idle countdown can clear the login first.
            _notice = WriteBackText.Join(_notice, _describe(checkout, opened.ConflictLabel), other);
            StatusMessage = WriteBackText.Join(_notice, Strings.Login_EnterPasskeys);
         }
         catch (InsufficientKdfParametersException ex)
         {
            AppServices.Log.Warn($"Failed to open database: {ErrorText.ForLog(ex)}");
            _reportOpenFailure(Strings.Title_InsufficientKdf, Strings.Msg_InsufficientKdf, source);
         }
         catch (Exception ex) when (SaveFailureText.IsExpected(ex) || ex is ArgumentException)
         {
            AppServices.Log.Warn($"Failed to open database: {ErrorText.ForLog(ex)}");
            if (ex is CorruptedSourceException && source?.ConflictLabel is { } completeCopy)
            {
               // The vault is damaged, but an interrupted session had left a complete copy of it.
               _notice = WriteBackText.Join(
                  _notice,
                  WriteBackText.Describe(VaultWriteBackResult.SourceDamaged, completeCopy),
                  WriteBackText.DescribeOther(source.TakeOtherLabel()));
               _reportError(Strings.Title_Error, string.Empty);
            }
            else
            {
               _reportOpenFailure(Strings.Title_Error, Strings.Format(nameof(Strings.Login_OpenFailed), SaveFailureText.DescribeReason(ex)), source);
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

            // The opening sent what an earlier session had left of this vault, or tried to.
            _ = Unsent?.RefreshAsync(send: false);
         }
      }

      private static string _describe(VaultCheckoutResult checkout, string? conflictLabel) => checkout switch
      {
         VaultCheckoutResult.RecoveredLocalChanges => Strings.Login_RecoveredLocalChanges,
         VaultCheckoutResult.StaleCopyKeptAsConflict => Strings.Format(nameof(Strings.Login_StaleCopyKeptAsConflict), conflictLabel),
         VaultCheckoutResult.LocalChangesLost => WriteBackText.Describe(VaultWriteBackResult.WorkingCopyDamaged, conflictLabel),
         _ => string.Empty,
      };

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
         _notice = string.Empty;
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
         catch (Exception ex) when (SaveFailureText.IsExpected(ex))
         {
            AppServices.Log.Warn($"Login failed: {ErrorText.ForLog(ex)}");
            _resetNow();
            _reportError(Strings.Title_Error, Strings.Format(nameof(Strings.Login_LoginFailed), SaveFailureText.DescribeReason(ex)));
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
            database.CloseQuietly();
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
         _unlocked = database;
         _isVaultShown = true;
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
               database?.CloseQuietly();
            }
         }
         finally
         {
            _showNotice();
            CredentialsReset?.Invoke(this, EventArgs.Empty);
         }
      }

      /// <summary>
      /// The vault is about to be shown: nothing typed at the login stays behind it. The open
      /// session goes on. <see cref="ShellCoordinator"/> calls it.
      /// </summary>
      public void ClearCredentials() => CredentialsCleared?.Invoke(this, EventArgs.Empty);

      /// <summary>
      /// The last changes of the vault that was open may be lost: it closed, but could not be
      /// written. Until <see cref="TellCloseProblems"/>.
      /// </summary>
      public bool HasCloseFailure => _closeFailure is not null;

      /// <summary>
      /// Reports what went wrong as the vault closed (<see cref="ErrorReported"/>), if anything
      /// did: its last write, or the clipboard, which could not be cleared. Not done when the
      /// vault closes: its view is then on its way out, and a dialog over it would go too.
      /// <see cref="ShellCoordinator"/> calls it once the login is shown again.
      /// </summary>
      public void TellCloseProblems()
      {
         _isVaultShown = false;
         if (_describeCloseProblems() is not { Length: > 0 } message)
         {
            return;
         }

         _notice = WriteBackText.Join(_notice, message);
         _isClipboardInDoubt = false;
         _closeFailure = null;
         _showNotice();
         ErrorReported?.Invoke(this, new LoginErrorEventArgs(Strings.Title_Error, message));
      }

      private string _describeCloseProblems() => WriteBackText.Join(
         _isClipboardInDoubt ? Strings.Login_ClipboardNotCleared : string.Empty,
         _closeFailure is { } failure
            ? Strings.Format(nameof(Strings.Login_CloseFailed), SaveFailureText.DescribeReason(failure))
            : string.Empty);

      // What a session left to tell, or what is still being done for it.
      private void _showNotice()
      {
         string notice = WriteBackText.Join(_notice, _describeCloseProblems());
         bool isWriting = notice.Length == 0 && _lastWrite is not null;
         StatusMessage = isWriting ? Strings.Login_WritingToFolder : notice;
         _isLastWriteShown = isWriting;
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

      // The changes of an interrupted session, or someone else's version, may have just been put
      // in a file of their own: opening the vault again would not tell it.
      private void _reportOpenFailure(string title, string message, IVaultSource? source)
      {
         _notice = WriteBackText.Join(
            _notice,
            source?.ConflictLabel is { } copy ? Strings.Format(nameof(Strings.Login_ChangesInConflictCopy), copy) : string.Empty,
            WriteBackText.DescribeOther(source?.TakeOtherLabel()));
         _reportError(title, message);
      }

      // With the notice: it can have come while the login was busy, and the next username
      // clears it. Without a message, the notice is what went wrong.
      private void _reportError(string title, string message)
      {
         string text = WriteBackText.Join(message, _notice);
         StatusMessage = text;
         ErrorReported?.Invoke(this, new LoginErrorEventArgs(title, text));
      }

      private async Task _pickVaultAsync()
      {
         if (AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         _idleTimer.Stop();
         if (UsesVaultFolder)
         {
            if (await dialogs.ShowAsync(new PickVaultRequest()).ConfigureAwait(true) is { } picked)
            {
               SelectVault(picked.Location, picked.DisplayName);
            }

            // The user may have chosen their first folder there.
            await _showVaultFolderAsync().ConfigureAwait(true);
            return;
         }

         string? path = await dialogs.PickOpenFileAsync(Strings.Filter_Pku, Strings.Title_OpenDatabase).ConfigureAwait(true);
         if (!string.IsNullOrWhiteSpace(path))
         {
            SelectVault(path, Path.GetFileName(path));
         }
      }

      private async Task _chooseVaultFolderAsync()
      {
         if (_folders is not { } folders)
         {
            return;
         }

         _idleTimer.Stop();
         PickedFolder picked;
         IsBusy = true;
         try
         {
            picked = await VaultFolderPrompt.PickAsync(folders).ConfigureAwait(true);
         }
         finally
         {
            IsBusy = false;
         }

         string problem = picked.Problem;
         if (picked.Folder is { } folder)
         {
            problem = VaultFolderPrompt.Keep(folder);

            // Instead of what asked for a folder.
            _showNotice();
         }

         if (problem.Length != 0)
         {
            _reportError(Strings.Title_Error, problem);
         }

         await _showVaultFolderAsync().ConfigureAwait(true);
      }

      private async Task _showVaultFolderAsync()
      {
         OnPropertyChanged(nameof(NeedsVaultFolder));
         string? folder = AppServices.DefaultVaultDirectory;
         if (_namedFolder != folder)
         {
            // The name can take as long as the last write of a vault to come.
            _namedFolder = folder;
            VaultFolderName = string.Empty;
         }

         string name = folder is not null && _folders is { } folders
            ? await VaultFolderPrompt.GetNameAsync(folders, folder).ConfigureAwait(true)
            : string.Empty;

         // Unless another one was chosen meanwhile. One that does not answer keeps the name it had.
         if (name.Length != 0 && AppServices.DefaultVaultDirectory == folder)
         {
            VaultFolderName = name;
         }
      }

      private void _raiseMenusEnabled()
      {
         OnPropertyChanged(nameof(MenusEnabled));
         OpenVaultCommand.RaiseCanExecuteChanged();
         NewUserCommand.RaiseCanExecuteChanged();
         AppSettingsCommand.RaiseCanExecuteChanged();
         GeneratePasswordCommand.RaiseCanExecuteChanged();
         ChooseVaultFolderCommand.RaiseCanExecuteChanged();
      }

      private async Task _showToolAsync<TResult>(IViewRequest<TResult> request)
      {
         _idleTimer.Stop();
         if (AppServices.Dialogs is { } dialogs)
         {
            _ = await dialogs.ShowAsync(request).ConfigureAwait(true);
         }

         // A vault can be created, or the settings changed, there: with them, the folder.
         if (UsesVaultFolder)
         {
            await _showVaultFolderAsync().ConfigureAwait(true);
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

         bool wasUnlocked = ReferenceEquals(_unlocked, database);
         _isCloseFailed = wasUnlocked && e.Failure is not null;
         if (wasUnlocked)
         {
            _closeFailure = e.Failure;
         }

         UiThread.Post(() => _endSessionOf(database, wasUnlocked, e));
      }

      // On the UI thread, it may still be inside Core's Close: a failure thrown from here would
      // keep the vault's view, and all who listen after the login, from learning that it closed.
      private void _endSessionOf(IDatabase database, bool wasUnlocked, LogoutEventArgs e)
      {
         try
         {
            // Whatever fails, the clipboard for one, the login is ready for the next vault.
            Teardown.RunAll(
               () =>
               {
                  if (ReferenceEquals(AppServices.Session.Database, database))
                  {
                     AppServices.Session.EndSession(closeDatabase: false);
                  }
               },
               () =>
               {
                  if (ReferenceEquals(_database, database))
                  {
                     _clearSessionState();
                  }
               },
               () =>
               {
                  if (wasUnlocked)
                  {
                     _followLastWrite();
                  }
               },
               () => SessionEnded?.Invoke(this, e));
         }
         catch (Exception ex) when (_logEnd(ex))
         {
            // Nobody waits for this: the vault is closed already.
         }
      }

      private static bool _logEnd(Exception exception)
      {
         AppServices.Log.Error($"Ending the session of a closed vault failed: {ErrorText.ForLog(exception)}");
         return true;
      }

      // A folder can take its time. Whatever the login shows meanwhile stays there.
      private void _followLastWrite()
      {
         _unlocked = null;
         if (UsesVaultFolder)
         {
            Task write = _session.FlushWriteBacksAsync(Timeout.InfiniteTimeSpan);
            _lastWrite = write.IsCompleted ? null : write;
            _ = _forgetLastWriteAsync(write);

            // The settings are at hand in the vault too: the folder can be another one by now.
            _ = _showVaultFolderAsync();
         }

         if (_isWaitingForUsername)
         {
            _showNotice();
         }
      }

      // The wait never fails: how the write ended is told by _onWriteBackCompleted.
      private async Task _forgetLastWriteAsync(Task write)
      {
         await write.ConfigureAwait(false);
         UiThread.Post(() =>
         {
            if (!ReferenceEquals(_lastWrite, write))
            {
               return;
            }

            _lastWrite = null;
            if (_isLastWriteShown)
            {
               _showNotice();
            }
         });
      }

      private void _onWriteBackCompleted(object? sender, VaultWriteBackEventArgs e)
      {
         // The vault's own view tells that one, and a later write can still succeed.
         bool isBehind = e.Result == VaultWriteBackResult.Failed && e.Stage != VaultWriteBackStage.Deletion;
         if (e.Message.Length == 0 || (isBehind && e.Stage == VaultWriteBackStage.Open))
         {
            return;
         }

         // It says that the changes are on this device. After a close that could not write them
         // there either, only the list tells what the folder lacks.
         string message = isBehind && _isCloseFailed ? string.Empty : e.Message;
         if (_isWaitingForUsername)
         {
            StatusMessage = WriteBackText.Join(_notice, _describeCloseProblems(), message);
         }

         if (isBehind && Unsent is { } unsent)
         {
            _ = _listUnsentAsync(unsent, message);
         }
         else
         {
            // Told once only: the user can leave to look at a conflict copy, and come back.
            _notice = WriteBackText.Join(_notice, message);
         }
      }

      // The list tells it from now on, until the folder has the changes.
      private async Task _listUnsentAsync(UnsentVaultsViewModel unsent, string failure)
      {
         if (!await unsent.RefreshAsync(send: false).ConfigureAwait(true) || !unsent.HasItems)
         {
            _notice = WriteBackText.Join(_notice, failure);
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

      private void _onClipboardNotCleared(object? sender, EventArgs e)
      {
         _isClipboardInDoubt = true;
         _showNotice();
         if (!_isVaultShown)
         {
            // Nobody shows the login again: the vault that was locked had no view.
            TellCloseProblems();
         }
      }
   }
}
