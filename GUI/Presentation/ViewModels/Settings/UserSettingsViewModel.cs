using Upsilon.Apps.Passkey.Core.Utils;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings
{
   /// <summary>
   /// User settings and vault lifecycle (create, save with credential change and
   /// rename, delete, import, export). Hosts open it after
   /// <see cref="ConfirmAccessAsync"/>, close it on <see cref="CloseRequested"/>
   /// (also raised when the session ends) and call <see cref="OnClosed"/> once it is closed.
   /// </summary>
   internal sealed class UserSettingsViewModel : ObservableObject, IDialogViewModel<bool>, ILanguageRefreshable, IDisposable
   {
      private readonly IDatabase? _database;
      private bool _disposed;

      public UserSettingsViewModel()
      {
         _database = AppServices.Session.Database;
         IUser? user = _database?.User;
         IsNewUser = user is null;
         Passkeys = new PasskeyListViewModel(user);

         SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy);
         DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => !IsBusy && !IsNewUser);
         ImportCommand = new AsyncRelayCommand(ImportAsync, () => !IsBusy && !IsNewUser);
         ExportJsonCommand = new AsyncRelayCommand(() => ExportAsync(json: true), () => !IsBusy && !IsNewUser);
         ExportCsvCommand = new AsyncRelayCommand(() => ExportAsync(json: false), () => !IsBusy && !IsNewUser);
         ViewActivitiesCommand = new AsyncRelayCommand(_viewActivitiesAsync, () => !IsNewUser);

         _showSettings(user?.Settings);

         if (user is not null)
         {
            Username = user.Username;
         }

         _previewing = true;

         if (_database is not null)
         {
            if (user is not null)
            {
               // Opening the settings counts as activity, and they close with the
               // session (auto-logout closes the vault directly).
               user.Shake();
               _database.DatabaseClosed += _database_DatabaseClosed;
            }

            // DatabaseClosed is raised after the user is cleared: a vault closed
            // before the subscription, even before these settings were built
            // (auto-logout, the session not ended yet), is caught here, and the
            // settings close rather than offer to create a vault.
            if (_database.User is null)
            {
               _requestClose();
            }
         }
      }

      // Shows the vault's settings, or a new vault's defaults: when the dialog
      // opens, and again after an import, since a save writes what it shows.
      private void _showSettings(ISettings? settings)
      {
         // An empty or unknown value shows as System (Windows) or the default accent.
         SelectedLanguage = LocalizationService.GetLanguageOrDefault(settings?.Language);
         SelectedTheme = ThemePreferences.GetOptionOrDefault(settings?.Theme);
         SelectedAccent = AccentPreferences.GetOptionOrDefault(settings?.Accent);

         if (settings is null)
         {
            return;
         }

         LogoutTimeout = settings.LogoutTimeout;
         CleaningClipboardTimeout = settings.CleaningClipboardTimeout;
         ShowPasswordDelay = settings.ShowPasswordDelay;
         NumberOfOldPasswordToKeep = settings.NumberOfOldPasswordToKeep;
         NumberOfMonthActivitiesToKeep = settings.NumberOfMonthActivitiesToKeep;

         AlertKindList notify = settings.AlertsToNotify;
         NotifyActivityReview = notify.Contains(AlertKinds.ActivityReview);
         NotifyPasswordUpdateReminder = notify.Contains(AlertKinds.PasswordUpdateReminder);
         NotifyDuplicatedPasswords = notify.Contains(AlertKinds.DuplicatedPasswords);
         NotifyPasswordLeaked = notify.Contains(AlertKinds.PasswordLeaked);
         NotifySecuritySettings = notify.Contains(AlertKinds.VaultSecuritySettings)
            || notify.Contains(AlertKinds.HostSecuritySettings);
         NotifyInsufficientPasskeys = notify.Contains(AlertKinds.InsufficientPasskeys);
         NotifyWeakPasskey = notify.Contains(AlertKinds.WeakPasskey);
         NotifyPasskeyLeaked = notify.Contains(AlertKinds.PasskeyLeaked);
         NotifyWeakAccountPassword = notify.Contains(AlertKinds.WeakAccountPassword);
         NotifyPasskeyReusedAsAccountPassword = notify.Contains(AlertKinds.PasskeyReusedAsAccountPassword);
      }

      // Live preview: once the dialog's values are loaded, picking a language,
      // theme, accent color or alert switch shows it at once. Nothing is written
      // to the vault: language, theme and accent are painted as picked, alerts
      // go through the broker's preview mask. Ended by EndPreview.
      private bool _previewing;
      private bool _saved;

      /// <summary>
      /// Ends the live preview when the dialog closes. Without a save, the
      /// language, theme, accent color and alerts shown go back to the saved
      /// user settings.
      /// </summary>
      public void EndPreview()
      {
         if (!_previewing)
         {
            return;
         }

         _previewing = false;
         AppServices.Session.Alerts.SetPreviewMask(null);
         if (_saved)
         {
            return;
         }

         // Back to the saved values: the vault's own, else Windows' and the default
         // accent; theme and accent in one repaint.
         ISettings? saved = AppServices.Session.User?.Settings;
         _ = LocalizationService.Apply(saved?.Language);
         AppServices.Theme?.Apply(
            ThemePreferences.GetCodeOrDefault(saved?.Theme),
            AccentPreferences.GetCodeOrDefault(saved?.Accent));
      }

      private void _previewLanguage()
      {
         if (_previewing)
         {
            _ = LocalizationService.Apply(SelectedLanguage.Code);
         }
      }

      // A theme or an accent picked: both are painted as picked, and only what
      // changed is repainted.
      private void _previewAppearance()
      {
         if (_previewing)
         {
            AppServices.Theme?.Apply(SelectedTheme.Code, SelectedAccent.Code);
         }
      }

      private void _previewAlerts()
      {
         if (_previewing && AppServices.Session.User is not null)
         {
            AppServices.Session.Alerts.SetPreviewMask(BuildAlertsToNotify());
         }
      }

      public bool IsNewUser { get; private set; }

      public PasskeyListViewModel Passkeys { get; }

      public ICommand SaveCommand { get; }
      public ICommand DeleteCommand { get; }
      public ICommand ImportCommand { get; }
      public ICommand ExportJsonCommand { get; }
      public ICommand ExportCsvCommand { get; }
      public ICommand ViewActivitiesCommand { get; }

      /// <summary>
      /// Raised once: before the session ends (credential change, creation,
      /// delete), after a plain save, or when the session ends while the view is
      /// open. The host closes the settings view synchronously.
      /// </summary>
      public event EventHandler? CloseRequested;

      /// <summary>Always true: the settings view gives no answer, as the other settings windows.</summary>
      public bool Result => true;

      /// <summary>
      /// True once the view model asked to close, also when the session ended
      /// before the host listened to <see cref="CloseRequested"/>: a host that
      /// shows the view after that closes it at once.
      /// </summary>
      public bool IsCloseRequested { get; private set; }

      public bool IsBusy
      {
         get;
         private set
         {
            if (SetProperty(ref field, value))
            {
               ICommand[] commands = [SaveCommand, DeleteCommand, ImportCommand, ExportJsonCommand, ExportCsvCommand];
               foreach (ICommand command in commands)
               {
                  (command as AsyncRelayCommand)?.RaiseCanExecuteChanged();
               }
            }
         }
      }

      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      } = _buildTitle();

      public string Username
      {
         get;
         set => SetProperty(ref field, value);
      } = Strings.Label_NewUser;

      public int LogoutTimeout
      {
         get;
         set
         {
            if (_setBounded(ref field, value, ISettings.MaxLogoutTimeout, nameof(LogoutTimeout)))
            {
               OnPropertyChanged(nameof(LogoutTimeoutChecked));
            }
         }
      } = 5;

      public bool LogoutTimeoutChecked
      {
         get => LogoutTimeout > 0;
         set
         {
            if (LogoutTimeoutChecked != value)
            {
               LogoutTimeout = value ? 5 : 0;
            }
         }
      }

      public int CleaningClipboardTimeout
      {
         get;
         set
         {
            if (_setBounded(ref field, value, ISettings.MaxCleaningClipboardTimeout, nameof(CleaningClipboardTimeout)))
            {
               OnPropertyChanged(nameof(CleaningClipboardTimeoutChecked));
            }
         }
      } = 30;

      public bool CleaningClipboardTimeoutChecked
      {
         get => CleaningClipboardTimeout > 0;
         set
         {
            if (CleaningClipboardTimeoutChecked != value)
            {
               CleaningClipboardTimeout = value ? 30 : 0;
            }
         }
      }

      public int ShowPasswordDelay
      {
         get;
         set
         {
            if (_setBounded(ref field, value, ISettings.MaxShowPasswordDelay, nameof(ShowPasswordDelay)))
            {
               OnPropertyChanged(nameof(ShowPasswordDelayChecked));
            }
         }
      } = 500;

      public bool ShowPasswordDelayChecked
      {
         get => ShowPasswordDelay > 0;
         set
         {
            if (ShowPasswordDelayChecked != value)
            {
               ShowPasswordDelay = value ? 500 : 0;
            }
         }
      }

      public int NumberOfOldPasswordToKeep
      {
         get;
         set
         {
            if (_setBounded(ref field, value, ISettings.MaxNumberOfOldPasswordToKeep, nameof(NumberOfOldPasswordToKeep)))
            {
               OnPropertyChanged(nameof(NumberOfOldPasswordToKeepChecked));
            }
         }
      }

      public bool NumberOfOldPasswordToKeepChecked
      {
         get => NumberOfOldPasswordToKeep > 0;
         set
         {
            if (NumberOfOldPasswordToKeepChecked != value)
            {
               NumberOfOldPasswordToKeep = value ? 10 : 0;
            }
         }
      }

      public int NumberOfMonthActivitiesToKeep
      {
         get;
         set
         {
            if (_setBounded(ref field, value, ISettings.MaxNumberOfMonthActivitiesToKeep, nameof(NumberOfMonthActivitiesToKeep)))
            {
               OnPropertyChanged(nameof(NumberOfMonthActivitiesToKeepChecked));
            }
         }
      }

      public bool NumberOfMonthActivitiesToKeepChecked
      {
         get => NumberOfMonthActivitiesToKeep > 0;
         set
         {
            if (NumberOfMonthActivitiesToKeepChecked != value)
            {
               NumberOfMonthActivitiesToKeep = value ? 12 : 0;
            }
         }
      }

      public bool NotifyActivityReview { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyPasswordUpdateReminder { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyDuplicatedPasswords { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyPasswordLeaked { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifySecuritySettings { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyInsufficientPasskeys { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyWeakPasskey { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyPasskeyLeaked { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyWeakAccountPassword { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;
      public bool NotifyPasskeyReusedAsAccountPassword { get; set { if (SetProperty(ref field, value)) { _previewAlerts(); } } } = true;

      public IReadOnlyList<AppLanguage> Languages
      {
         get;
         private set => SetProperty(ref field, value);
      } = LocalizationService.Supported;

      public AppLanguage SelectedLanguage
      {
         get;
         set
         {
            if (value is not null)
            {
               // A list rebuilt after a language switch re-selects the same code:
               // only a different pick is previewed.
               AppLanguage? previous = field;
               bool picked = previous is null || !string.Equals(previous.Code, value.Code, StringComparison.Ordinal);
               _ = SetProperty(ref field, value);
               if (picked)
               {
                  _previewLanguage();
               }
            }
         }
      } = LocalizationService.GetLanguageOrDefault(null);

      public IReadOnlyList<AppThemeOption> Themes
      {
         get;
         private set => SetProperty(ref field, value);
      } = ThemePreferences.Options;

      public AppThemeOption SelectedTheme
      {
         get;
         set
         {
            if (value is not null)
            {
               AppThemeOption? previous = field;
               bool picked = previous is null || !string.Equals(previous.Code, value.Code, StringComparison.Ordinal);
               _ = SetProperty(ref field, value);
               if (picked)
               {
                  _previewAppearance();
               }
            }
         }
      } = ThemePreferences.GetOptionOrDefault(null);

      public IReadOnlyList<AppAccentOption> Accents
      {
         get;
         private set => SetProperty(ref field, value);
      } = AccentPreferences.Options;

      public AppAccentOption SelectedAccent
      {
         get;
         set
         {
            if (value is not null)
            {
               AppAccentOption? previous = field;
               bool picked = previous is null || !string.Equals(previous.Code, value.Code, StringComparison.Ordinal);
               _ = SetProperty(ref field, value);
               if (picked)
               {
                  _previewAppearance();
               }
            }
         }
      } = AccentPreferences.GetOptionOrDefault(null);

      private static IDialogService _dialogs
         => AppServices.Dialogs ?? throw new InvalidOperationException("No dialog service registered.");

      private static IFileExchange _files => AppServices.Files ?? new PathFileExchange(_dialogs);

      private static readonly string[] _importExtensions = [".json", ".csv"];

      /// <summary>
      /// The gate before the settings open: true without a session (new user),
      /// otherwise <see cref="ConfirmStoredCredentialsAsync"/>, and only if the
      /// confirmed vault is still open and the session's once the prompt is
      /// answered. A vault closed by auto-logout, before the session ended, is
      /// refused: its settings would open as a new user's. Hosts run it in their
      /// <see cref="UserSettingsRequest"/> handler, the one place that opens the
      /// settings, so no caller can skip it.
      /// </summary>
      public static async Task<bool> ConfirmAccessAsync()
      {
         if (AppServices.Session.Database is not { } database)
         {
            return true;
         }

         return await ConfirmStoredCredentialsAsync().ConfigureAwait(true) && _isCurrent(database);
      }

      /// <summary>
      /// Re-type the vault's current username and ordered passkeys. Required
      /// before opening settings on an unlocked vault, changing credentials and deleting.
      /// </summary>
      public static async Task<bool> ConfirmStoredCredentialsAsync()
      {
         if (AppServices.Session.Database?.User is not { } user)
         {
            return false;
         }

         string[] credentials = [user.Username, .. user.Passkeys];
         try
         {
            return await _dialogs.ShowAsync(new ConfirmCredentialsRequest(credentials, IsNew: false)).ConfigureAwait(true);
         }
         finally
         {
            Array.Clear(credentials);
         }
      }

      public AlertKindList BuildAlertsToNotify()
      {
         List<string> kinds = [];

         if (NotifyActivityReview)
         {
            kinds.Add(AlertKinds.ActivityReview);
         }

         if (NotifyDuplicatedPasswords)
         {
            kinds.Add(AlertKinds.DuplicatedPasswords);
         }

         if (NotifyPasswordUpdateReminder)
         {
            kinds.Add(AlertKinds.PasswordUpdateReminder);
         }

         if (NotifyPasswordLeaked)
         {
            kinds.Add(AlertKinds.PasswordLeaked);
         }

         if (NotifySecuritySettings)
         {
            kinds.Add(AlertKinds.VaultSecuritySettings);
            kinds.Add(AlertKinds.HostSecuritySettings);
         }

         if (NotifyInsufficientPasskeys)
         {
            kinds.Add(AlertKinds.InsufficientPasskeys);
         }

         if (NotifyWeakPasskey)
         {
            kinds.Add(AlertKinds.WeakPasskey);
         }

         if (NotifyPasskeyLeaked)
         {
            kinds.Add(AlertKinds.PasskeyLeaked);
         }

         if (NotifyWeakAccountPassword)
         {
            kinds.Add(AlertKinds.WeakAccountPassword);
         }

         if (NotifyPasskeyReusedAsAccountPassword)
         {
            kinds.Add(AlertKinds.PasskeyReusedAsAccountPassword);
         }

         return new AlertKindList(kinds);
      }

      public async Task SaveAsync()
      {
         if (IsBusy || !_canAct)
         {
            return;
         }

         IsBusy = true;
         string[] passkeys = [];
         try
         {
            string username = CredentialRules.NormalizeUsername(Username);
            string error = username.Length == 0 ? Strings.Msg_UsernameEmpty : Passkeys.ValidationError();
            if (error.Length != 0)
            {
               await _dialogs.ErrorAsync(error, Strings.Title_Error).ConfigureAwait(true);
               return;
            }

            Username = username;
            passkeys = Passkeys.RevealAll();

            if (_database is not null)
            {
               await _saveExistingAsync(_database, username, passkeys).ConfigureAwait(true);
            }
            else
            {
               await _createAsync(username, passkeys).ConfigureAwait(true);
            }
         }
         finally
         {
            Array.Clear(passkeys);
            IsBusy = false;
         }
      }

      public async Task DeleteAsync()
      {
         if (IsBusy || _database is null || !_canAct)
         {
            return;
         }

         IsBusy = true;
         try
         {
            // The prompts can outlive the session: once it ended, nothing is deleted.
            if (await _dialogs.ConfirmAsync(Strings.Msg_DeleteUserConfirm1, Strings.Title_ConfirmationRequired).ConfigureAwait(true) != DialogResult.Yes
               || await _dialogs.ConfirmAsync(Strings.Msg_DeleteUserConfirm2, Strings.Title_ConfirmationRequired, DialogButtons.YesNoCancel, DialogIcon.Warning).ConfigureAwait(true) != DialogResult.Yes
               || !await ConfirmStoredCredentialsAsync().ConfigureAwait(true)
               || !_canAct)
            {
               return;
            }

            string username = Username;
            Passkeys.ClearSecrets();
            _requestClose();

            string problem = await _tryDeleteAsync().ConfigureAwait(true);
            if (problem.Length == 0)
            {
               await _dialogs.InfoAsync(Strings.Format(nameof(Strings.Msg_UserDeleted), username), Strings.Title_Success).ConfigureAwait(true);
            }
            else
            {
               await _dialogs.ErrorAsync(problem, Strings.Title_Error).ConfigureAwait(true);
            }
         }
         finally
         {
            IsBusy = false;
         }
      }

      /// <returns>What is still there, and why, to tell the user; empty once all of it is deleted.</returns>
      private static async Task<string> _tryDeleteAsync()
      {
         try
         {
            return await AppServices.Session.DeleteVaultAsync().ConfigureAwait(true) switch
            {
               VaultDeleteResult.Deleted => string.Empty,
               VaultDeleteResult.ChangedElsewhere => Strings.Login_VaultDeleteRefused,
               VaultDeleteResult.SessionEnded => Strings.Msg_SessionEndedBeforeDelete,
               VaultDeleteResult.LeftoverKept => Strings.Msg_VaultLeftoverKept,
               _ => Strings.Msg_VaultDeleteFailed,
            };
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
         {
            AppServices.Log.Error($"Vault delete failed: {ErrorText.ForLog(ex)}");
            return ex is ExternalVaultReplacedException ? Strings.Login_VaultDeleteRefused : Strings.Msg_VaultDeleteFailed;
         }
      }

      public async Task ImportAsync()
      {
         if (IsBusy || _database is not { User: not null } database || !_canAct)
         {
            return;
         }

         IsBusy = true;
         try
         {
            string? problem = await _savePendingChangesAsync(database, Strings.Msg_ImportData).ConfigureAwait(true)
               ? await _importPickedFileAsync(database).ConfigureAwait(true)
               : null;
            if (problem is null)
            {
               return;
            }

            if (problem.Length == 0)
            {
               // The import can replace the alerts to notify, and the broker
               // keeps the saved mask for the session: re-read it now.
               AppServices.Session.Alerts.RefreshSavedMask();
               await _dialogs.InfoAsync(Strings.Msg_ImportSuccess, Strings.Title_ImportSuccess).ConfigureAwait(true);
            }
            else
            {
               await _dialogs.ErrorAsync(problem, Strings.Title_ImportFailed).ConfigureAwait(true);
            }
         }
         finally
         {
            IsBusy = false;
         }
      }

      /// <returns>
      /// What went wrong, to tell the user; empty once the data is in the vault, <c>null</c>
      /// when there is nothing to say.
      /// </returns>
      private async Task<string?> _importPickedFileAsync(IDatabase database)
      {
         string? problem = null;
         try
         {
            if (await _files.OpenReadAsync(Strings.Title_ImportData, _importExtensions).ConfigureAwait(true) is { } file)
            {
               await using (file.ConfigureAwait(true))
               {
                  // The picker can outlive the session: once it ended, nothing is imported.
                  problem = _canAct ? await _importAsync(database, file).ConfigureAwait(true) : null;
               }
            }

            return problem;
         }
         catch (Exception ex) when (_isFileFailure(ex))
         {
            // Once the data was read, a file that does not close well changes nothing.
            AppServices.Log.Error($"The file to import failed: {ErrorText.ForLog(ex)}");
            return problem ?? Strings.Format(nameof(Strings.Msg_PickedFileFailed), ErrorText.Describe(ex));
         }
      }

      /// <returns>What went wrong, to tell the user; empty once the data is in the vault.</returns>
      private async Task<string> _importAsync(IDatabase database, ExchangeFile file)
      {
         try
         {
            ImportExportError imported = _importExtensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)
               ? await database.ImportFromStreamAsync(file.Stream, file.Extension).ConfigureAwait(true)
               : ImportExportError.ExtensionFileNotSupported;
            if (imported != ImportExportError.None)
            {
               return _describe(Strings.Msg_ImportFailed, imported);
            }

            _showImportedSettings(database);
            return string.Empty;
         }
         catch (Exception ex) when (SaveFailureText.IsExpected(ex))
         {
            // Not the file, whose failures are results: the save that follows the import. The
            // data is in the vault then, as changes that are not saved.
            AppServices.Log.Error($"Import failed: {ErrorText.ForLog(ex)}");
            _showImportedSettings(database);
            return SaveFailureText.Describe(database, ex);
         }
      }

      // The import replaced the settings: show them, or a save would write back those the
      // dialog opened with.
      private void _showImportedSettings(IDatabase database)
      {
         if (database.User is { } user)
         {
            _showSettings(user.Settings);
         }
      }

      private static string _describe(string failure, ImportExportError error)
         => $"{failure}\n{EnumDisplayHelper.FormatFieldValue(nameof(ImportExportError), error.ToString())}";

      // Those announced by IFileExchange.
      private static bool _isFileFailure(Exception ex)
         => ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException;

      public async Task ExportAsync(bool json)
      {
         if (IsBusy || _database is not { User: not null } database || !_canAct)
         {
            return;
         }

         IsBusy = true;
         try
         {
            if (!await _savePendingChangesAsync(database, Strings.Msg_ExportData).ConfigureAwait(true)
               || await _dialogs.ConfirmAsync(Strings.Msg_ExportPlaintextWarning, Strings.Title_ExportPlaintextWarning, DialogButtons.YesNo, DialogIcon.Warning).ConfigureAwait(true) != DialogResult.Yes
               || !_canAct)
            {
               return;
            }

            string? problem = await _exportToPickedFileAsync(database, json).ConfigureAwait(true);
            if (problem is null)
            {
               return;
            }

            if (problem.Length == 0)
            {
               await _dialogs.InfoAsync(Strings.Msg_ExportSuccess, Strings.Title_ExportSuccess).ConfigureAwait(true);
            }
            else
            {
               await _dialogs.ErrorAsync(problem, Strings.Title_ExportFailed).ConfigureAwait(true);
            }
         }
         finally
         {
            IsBusy = false;
         }
      }

      /// <returns>
      /// What went wrong, to tell the user; empty once the file is complete, <c>null</c> when
      /// they gave up.
      /// </returns>
      private async Task<string?> _exportToPickedFileAsync(IDatabase database, bool json)
      {
         string extension = json ? ".json" : ".csv";
         ExchangeFile? file = null;
         bool isStarted = false;
         bool isLeftInClear = false;
         string? problem = null;
         try
         {
            file = await _files.OpenWriteAsync(
               json ? Strings.Title_ExportJson : Strings.Title_ExportCsv,
               $"{database.User?.ItemId}-{DateTime.Now:yyyyMMddHHmm}{extension}",
               extension).ConfigureAwait(true);
            if (file is null)
            {
               return null;
            }

            await using (file.ConfigureAwait(true))
            {
               // The picker can outlive the session: once it ended, nothing is exported.
               isStarted = _canAct;
               problem = isStarted
                  ? await _exportAsync(database, file, extension).ConfigureAwait(true)
                  : _isCurrent(database) ? null : Strings.Msg_SessionEndedBeforeExport;
            }
         }
         catch (Exception ex) when (_isFileFailure(ex))
         {
            AppServices.Log.Error($"The exported file failed: {ErrorText.ForLog(ex)}");
            problem = Strings.Format(nameof(Strings.Msg_PickedFileFailed), ErrorText.Describe(ex));
         }
         finally
         {
            // Whatever stopped it, no part of an export stays: it is in clear.
            if (file is not null && problem?.Length != 0)
            {
               isLeftInClear = !await Task.Run(file.TryDiscard).ConfigureAwait(true) && isStarted;
            }
         }

         return isLeftInClear ? $"{problem}\n{Strings.Msg_ExportLeftInClear}" : problem;
      }

      /// <returns>What went wrong, to tell the user; empty once everything is written.</returns>
      private static async Task<string> _exportAsync(IDatabase database, ExchangeFile file, string extension)
      {
         try
         {
            ImportExportError exported = await database.ExportToStreamAsync(file.Stream, extension).ConfigureAwait(true);
            return exported == ImportExportError.None ? string.Empty : _describe(Strings.Msg_ExportFailed, exported);
         }
         catch (Exception ex) when (SaveFailureText.IsExpected(ex))
         {
            // Not the file, whose failures are results.
            AppServices.Log.Error($"Export failed: {ErrorText.ForLog(ex)}");
            return database.User is null ? Strings.Msg_SessionEndedBeforeExport : SaveFailureText.Describe(database, ex);
         }
      }

      public void OnLanguageChanged()
      {
         string languageCode = SelectedLanguage.Code;
         string themeCode = SelectedTheme.Code;
         string accentCode = SelectedAccent.Code;
         Title = _buildTitle();
         Languages = LocalizationService.Supported;
         Themes = ThemePreferences.Options;
         Accents = AccentPreferences.Options;
         SelectedLanguage = LocalizationService.GetLanguageOrDefault(languageCode);
         SelectedTheme = ThemePreferences.GetOptionOrDefault(themeCode);
         SelectedAccent = AccentPreferences.GetOptionOrDefault(accentCode);
      }

      public void OnThemeChanged() => Passkeys.OnThemeChanged();

      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;
         _database?.DatabaseClosed -= _database_DatabaseClosed;
         Passkeys.Dispose();
         CloseRequested = null;
      }

      /// <summary>
      /// Once the view is closed, however it closed: ends the live preview
      /// (<see cref="EndPreview"/>), then disposes. Idempotent.
      /// </summary>
      public void OnClosed()
      {
         EndPreview();
         Dispose();
      }

      // Raises CloseRequested once. DatabaseClosed is dropped first: the view is
      // closed before the session the VM ends next reaches the vault window, and
      // that end does not close it a second time.
      private void _requestClose()
      {
         if (IsCloseRequested || _disposed)
         {
            return;
         }

         IsCloseRequested = true;
         _database?.DatabaseClosed -= _database_DatabaseClosed;
         CloseRequested?.Invoke(this, EventArgs.Empty);
      }

      // Raised on the closing thread (the session timer on auto-logout).
      private void _database_DatabaseClosed(object? sender, LogoutEventArgs e)
         => UiThread.Post(_requestClose);

      // The vault is still open and still the session's. DatabaseClosed reaches
      // _requestClose through the UI queue, and prompts can outlive the session:
      // actions check this again once their prompts are answered.
      private static bool _isCurrent(IDatabase database)
         => ReferenceEquals(AppServices.Session.Database, database) && database.User is not null;

      // Not once they asked to close or were closed: the app may have left with them.
      private bool _isOpen => !_disposed && !IsCloseRequested;

      // The settings act only on the session they opened on: their vault, still
      // open, or no session at all for a new user.
      private bool _canAct
         => _isOpen
            && (_database is null ? AppServices.Session.Database is null : _isCurrent(_database));

      private async Task _createAsync(string username, string[] passkeys)
      {
         if (AppServices.VaultSources is not { } factory
            || (AppServices.DefaultVaultDirectory is null && AppServices.FolderVaults is null))
         {
            return;
         }

         if (!await _dialogs.ShowAsync(new ConfirmCredentialsRequest([username, .. passkeys], IsNew: true)).ConfigureAwait(true))
         {
            return;
         }

         IVaultSource source;
         try
         {
            if (await _chooseNewLocationAsync(factory, AppServices.Cryptography.GetHash(username) + ".pku").ConfigureAwait(true) is not { } location)
            {
               return;
            }

            source = await factory.CreateAsync(location).ConfigureAwait(true);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
         {
            await _showCreationFailureAsync(ex).ConfigureAwait(true);
            return;
         }

         IDatabase database;
         try
         {
            // A working copy only exists, and is only written back, once checked out.
            _ = await AppServices.Session.RunSourceOperationAsync(() => source.CheckoutAsync()).ConfigureAwait(true);
            database = await Core.Models.Database.CreateAsync(
               AppServices.Cryptography,
               AppServices.Serialization,
               AppServices.PasswordFactory,
               AppServices.Clipboard ?? throw new InvalidOperationException("No clipboard service registered."),
               AppServices.SecretProtector,
               source.WorkingPath,
               username,
               passkeys).ConfigureAwait(true);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
         {
            _ = await AppServices.Session.RunSourceOperationAsync(async () =>
            {
               await source.DisposeAsync().ConfigureAwait(false);
               return true;
            }).ConfigureAwait(true);
            await _showCreationFailureAsync(ex).ConfigureAwait(true);
            return;
         }

         AppServices.Session.TrackVaultSource(database, source);

         // The settings closed while the vault was being created, and the app may have
         // left with them: no session opens, and nothing is asked.
         if (!_canAct)
         {
            await _saveThenCloseAsync(database, username, passkeys).ConfigureAwait(true);
            return;
         }

         // Saved or not (it then keeps its first settings), the new vault never stays
         // open behind the login window.
         try
         {
            AppServices.Session.StartSession(database);
            if (await _applyAndSaveAsync(database, username, passkeys).ConfigureAwait(true))
            {
               Passkeys.ClearSecrets();

               // The session ends only after this message: it does not show once the settings closed.
               if (_isOpen)
               {
                  await _dialogs.InfoAsync(Strings.Format(nameof(Strings.Msg_UserCreated), username), Strings.Title_Success).ConfigureAwait(true);
               }

               _requestClose();
            }
         }
         finally
         {
            _endSessionOf(database);
         }
      }

      /// <summary>
      /// Asks where the new vault goes: the user's vault folder, or somewhere else.
      /// </summary>
      /// <returns><c>null</c> when nothing is to be created: the user was told why, or decided it.</returns>
      private async Task<string?> _chooseNewLocationAsync(IVaultSourceFactory factory, string fileName)
      {
         (string? location, string name) = AppServices.FolderVaults is { } folders
            ? (await _pickFolderForAsync(folders, fileName).ConfigureAwait(true), fileName)
            : await _pickPathForAsync(factory, fileName).ConfigureAwait(true);

         // The prompts can outlive the settings: once those closed, nothing is created.
         if (location is null || !_canAct)
         {
            return null;
         }

         if (await factory.ExistsAsync(location).ConfigureAwait(true))
         {
            await _dialogs.ErrorAsync(Strings.Format(nameof(Strings.Msg_VaultTargetExists), NameText.Show(name)), Strings.Title_Error).ConfigureAwait(true);
            return null;
         }

         // A folder can be slow to answer.
         return _canAct ? location : null;
      }

      private static async Task<(string? Location, string Name)> _pickPathForAsync(IVaultSourceFactory factory, string fileName)
      {
         string path = factory.Locate(AppServices.DefaultVaultDirectory ?? string.Empty, fileName);
         if (await _dialogs.ConfirmAsync(Strings.Format(nameof(Strings.Msg_UseDefaultLocation), path), Strings.Title_UseDefaultLocation).ConfigureAwait(true) == DialogResult.Yes)
         {
            return (path, fileName);
         }

         string? picked = await _dialogs.PickSaveFileAsync(Strings.Filter_Pku, Strings.Title_NewUserDatabase, fileName, Path.GetDirectoryName(path)).ConfigureAwait(true);
         return string.IsNullOrEmpty(picked) ? (null, fileName) : (picked, Path.GetFileName(picked));
      }

      private static async Task<string?> _pickFolderForAsync(FolderVaults folders, string fileName)
      {
         if (AppServices.DefaultVaultDirectory is { } usual)
         {
            string label = await folders.GetFolderLabelAsync(usual).ConfigureAwait(true);
            if (await _dialogs.ConfirmAsync(Strings.Format(nameof(Strings.Msg_UseDefaultLocation), label), Strings.Title_UseDefaultLocation).ConfigureAwait(true) == DialogResult.Yes)
            {
               return folders.Locate(usual, fileName);
            }
         }

         PickedFolder picked = await VaultFolderPrompt.PickOrStartWithAsync(folders).ConfigureAwait(true);
         if (picked.Problem.Length != 0)
         {
            await _dialogs.ErrorAsync(picked.Problem, Strings.Title_Error).ConfigureAwait(true);
         }

         return picked.Folder is { } other ? folders.Locate(other, fileName) : null;
      }

      private static Task _showCreationFailureAsync(Exception failure)
      {
         AppServices.Log.Error($"Vault creation failed: {ErrorText.ForLog(failure)}");
         return _dialogs.ErrorAsync(
            Strings.Format(nameof(Strings.Msg_VaultCreateFailed), Environment.NewLine, ErrorText.Describe(failure)),
            Strings.Title_Error);
      }

      // Its own session only: once the settings closed, another vault may have been
      // opened. This one is then closed already, unless its session failed to start.
      private static void _endSessionOf(IDatabase database)
      {
         if (ReferenceEquals(AppServices.Session.Database, database))
         {
            AppServices.Session.EndSession();
         }
         else
         {
            database.CloseQuietly();
         }
      }

      /// <summary>
      /// Saves the values chosen for a new vault, then closes it: those Core creates it
      /// with turn auto-logout and the clipboard cleaning off.
      /// </summary>
      private async Task _saveThenCloseAsync(IDatabase database, string username, string[] passkeys)
      {
         string problem;
         try
         {
            problem = await _trySaveAsync(database, username, passkeys).ConfigureAwait(true);
         }
         finally
         {
            // Writes to the file too: what failed the save often fails it as well, and is told below.
            database.CloseQuietly();
         }

         if (problem.Length != 0)
         {
            await _dialogs.ErrorAsync(problem, Strings.Title_Error).ConfigureAwait(true);
         }
      }

      private async Task _saveExistingAsync(IDatabase database, string username, string[] passkeys)
      {
         // Checked by the caller, but an auto-logout can come at any time.
         if (database.User is not { } user)
         {
            await _dialogs.ErrorAsync(Strings.Msg_SessionEndedBeforeSave, Strings.Title_Error).ConfigureAwait(true);
            return;
         }

         string oldFileName = AppServices.Cryptography.GetHash(user.Username) + ".pku";
         string newFileName = AppServices.Cryptography.GetHash(username) + ".pku";

         string[] oldPasskeys = [.. user.Passkeys];
         bool credentialsChanged;
         try
         {
            credentialsChanged = oldFileName != newFileName || AppServices.Serialization.AreDifferent(oldPasskeys, passkeys);
         }
         finally
         {
            Array.Clear(oldPasskeys);
         }

         // Only a vault still named after the username hash is renamed; any other
         // name was chosen by the user and stays.
         bool rename = credentialsChanged
            && oldFileName != newFileName
            && string.Equals(Path.GetFileName(database.DatabaseFile), oldFileName, StringComparison.OrdinalIgnoreCase);

         // The prompts can outlive the session: once it ended, nothing changes.
         if (credentialsChanged
            && (!await ConfirmStoredCredentialsAsync().ConfigureAwait(true)
               || !await _dialogs.ShowAsync(new ConfirmCredentialsRequest([username, .. passkeys], IsNew: true)).ConfigureAwait(true)
               || !_canAct))
         {
            return;
         }

         if (rename
            && AppServices.Capabilities.SupportsFileSystemPaths
            && Path.GetDirectoryName(database.DatabaseFile) is { } directory
            && File.Exists(Path.Join(directory, newFileName)))
         {
            await _dialogs.ErrorAsync(Strings.Format(nameof(Strings.Msg_VaultTargetExists), newFileName), Strings.Title_Error).ConfigureAwait(true);
            return;
         }

         VaultRename? renaming = rename ? new VaultRename(newFileName) : null;
         if (!await _applyAndSaveAsync(database, username, passkeys, renaming).ConfigureAwait(true))
         {
            return;
         }

         if (!credentialsChanged)
         {
            await _dialogs.InfoAsync(Strings.Format(nameof(Strings.Msg_UserUpdated), username), Strings.Title_Success).ConfigureAwait(true);
            _requestClose();
            return;
         }

         Passkeys.ClearSecrets();
         await _dialogs.InfoAsync(Strings.Format(nameof(Strings.Msg_CredentialsUpdated), username), Strings.Title_Success).ConfigureAwait(true);
         _requestClose();

         // The message can outlive the session: it may have ended, and renamed the vault, by itself.
         _endSessionOf(database);

         if (renaming is not null
            && await renaming.Outcome.ConfigureAwait(true) is { Renamed: false } outcome)
         {
            // The vault that has the old name is then someone else's, or a damaged one.
            string text = outcome.WriteBack is VaultWriteBackResult.Conflict or VaultWriteBackResult.SourceDamaged
               ? nameof(Strings.Msg_VaultRenameConflict)
               : nameof(Strings.Msg_VaultRenameKept);
            await _dialogs.WarnAsync(
               Strings.Format(text, Environment.NewLine, outcome.Location ?? oldFileName),
               Strings.Title_Error).ConfigureAwait(true);
         }
      }

      /// <summary>
      /// Saves the edited values in the open session (<see cref="_trySaveAsync"/>):
      /// warns first when no alert is to be notified, and shows why a save failed.
      /// </summary>
      private async Task<bool> _applyAndSaveAsync(IDatabase database, string username, string[] passkeys, VaultRename? renaming = null)
      {
         if (BuildAlertsToNotify().Count == 0)
         {
            await _dialogs.WarnAsync(Strings.Msg_NoAlertsToNotify, Strings.Title_NoAlertsToNotify).ConfigureAwait(true);

            // The warning can outlive the session: once it ended, nothing is saved.
            if (!_isCurrent(database))
            {
               return false;
            }
         }

         string problem = await _trySaveAsync(database, username, passkeys, renaming).ConfigureAwait(true);
         if (problem.Length != 0)
         {
            await _dialogs.ErrorAsync(problem, Strings.Title_Error).ConfigureAwait(true);
            return false;
         }

         // Completes at once on hosts with paths. Whatever a folder answers, the login or the
         // vault's view tells it.
         _ = await AppServices.Session.FlushWriteBacksAsync(FolderNoticeViewModel.Patience).ConfigureAwait(true);

         // The broker keeps the saved alert mask (reading it again on every scan
         // would count as activity and keep the vault awake): re-read it now.
         _saved = true;
         AppServices.Session.Alerts.RefreshSavedMask();
         AppServices.Session.ApplySessionLanguage();
         AppServices.Session.ApplySessionAppearance();
         return true;
      }

      /// <summary>
      /// Applies the edited values and saves; restores the previous values when saving fails,
      /// unless the session ended: nothing is left to restore then.
      /// </summary>
      /// <param name="renaming">Set when the vault's file is named after the username, and that changes.</param>
      /// <returns>Why the vault could not be saved, to tell the user; else empty.</returns>
      private async Task<string> _trySaveAsync(IDatabase database, string username, string[] passkeys, VaultRename? renaming = null)
      {
         if (database.User is not { } user)
         {
            return Strings.Msg_SessionEndedBeforeSave;
         }

         ISettings settings = user.Settings;
         string oldUsername = user.Username;
         string[] oldPasskeys = [.. user.Passkeys];
         (int, int, int, int, string, string, string, AlertKindList, int) oldSettings = (
            settings.LogoutTimeout,
            settings.CleaningClipboardTimeout,
            settings.ShowPasswordDelay,
            settings.NumberOfOldPasswordToKeep,
            settings.Language,
            settings.Theme,
            settings.Accent,
            settings.AlertsToNotify,
            settings.NumberOfMonthActivitiesToKeep);

         try
         {
            user.Username = username;
            user.Passkeys = passkeys;
            settings.LogoutTimeout = LogoutTimeout;
            settings.CleaningClipboardTimeout = CleaningClipboardTimeout;
            settings.ShowPasswordDelay = ShowPasswordDelay;
            settings.NumberOfOldPasswordToKeep = NumberOfOldPasswordToKeep;
            settings.NumberOfMonthActivitiesToKeep = NumberOfMonthActivitiesToKeep;
            settings.Language = _keptOrPicked(settings.Language, SelectedLanguage.Code, static c => LocalizationService.GetLanguageOrDefault(c).Code);
            settings.Theme = _keptOrPicked(settings.Theme, SelectedTheme.Code, ThemePreferences.GetCodeOrDefault);
            settings.Accent = _keptOrPicked(settings.Accent, SelectedAccent.Code, AccentPreferences.GetCodeOrDefault);
            settings.AlertsToNotify = BuildAlertsToNotify();

            await (renaming is null
               ? database.SaveAsync()
               : AppServices.Session.SaveThenRenameAtEndAsync(database, renaming)).ConfigureAwait(true);
            return string.Empty;
         }
         // ArgumentException: a setting refused by the vault (out of its bounds).
         catch (Exception ex) when (SaveFailureText.IsExpected(ex) || ex is ArgumentException)
         {
            AppServices.Log.Error($"User settings save failed: {ErrorText.ForLog(ex)}");
            if (database.User is null)
            {
               return Strings.Msg_SessionEndedBeforeSave;
            }

            try
            {
               user.Username = oldUsername;
               user.Passkeys = oldPasskeys;
               (settings.LogoutTimeout,
                  settings.CleaningClipboardTimeout,
                  settings.ShowPasswordDelay,
                  settings.NumberOfOldPasswordToKeep,
                  settings.Language,
                  settings.Theme,
                  settings.Accent,
                  settings.AlertsToNotify,
                  settings.NumberOfMonthActivitiesToKeep) = oldSettings;
            }
            // The last value is written to the file at once: this fails again when the file
            // is what failed the save. The first failure is the one to tell.
            catch (Exception again) when (SaveFailureText.IsExpected(again))
            {
               AppServices.Log.Warn($"Restoring the user settings failed: {ErrorText.ForLog(again)}");
            }

            // Undo would go back through the refused values, one by one.
            database.EditHistory.Clear();

            // Saving again never works on a replaced file: this text says what to do.
            string reason = ex is ExternalVaultReplacedException
               ? Strings.Msg_VaultReplacedExternally
               : SaveFailureText.DescribeReason(ex);
            return Strings.Format(nameof(Strings.Msg_UserSaveFailed), Environment.NewLine, reason);
         }
         finally
         {
            Array.Clear(oldPasskeys);
         }
      }

      private static async Task<bool> _savePendingChangesAsync(IDatabase database, string title)
      {
         if (database.User is not { } user)
         {
            return false;
         }

         if (!user.HasChanged())
         {
            return true;
         }

         // The prompt can outlive the session: once it ended, nothing is saved.
         if (await _dialogs.ConfirmAsync(Strings.Msg_SaveBeforeContinue, title, DialogButtons.OKCancel, DialogIcon.None).ConfigureAwait(true) != DialogResult.OK
            || !_isCurrent(database))
         {
            return false;
         }

         try
         {
            await database.SaveAsync().ConfigureAwait(true);
            return true;
         }
         catch (Exception ex) when (SaveFailureText.IsExpected(ex))
         {
            AppServices.Log.Error($"Vault save failed: {ErrorText.ForLog(ex)}");
            await _dialogs.ErrorAsync(SaveFailureText.Describe(database, ex), Strings.Title_Error).ConfigureAwait(true);
            return false;
         }
      }

      private static Task _viewActivitiesAsync()
         => AppServices.Session.User is { } user
            ? _dialogs.ShowAsync(new ActivitiesRequest(NeedsReview: false, SearchCriteria: user.ItemId))
            : Task.CompletedTask;

      /// <summary>
      /// Stores <paramref name="value"/> brought within [0, <paramref name="max"/>].
      /// When the bound changes the value, the property is raised even if the
      /// stored value stays the same, so the view shows the bounded value
      /// rather than what was typed.
      /// </summary>
      private bool _setBounded(ref int field, int value, int max, string propertyName)
      {
         int bounded = Math.Clamp(value, 0, max);

         if (SetProperty(ref field, bounded, propertyName))
         {
            return true;
         }

         if (bounded != value)
         {
            OnPropertyChanged(propertyName);
         }

         return false;
      }

      private static string _buildTitle()
         => AppServices.Session.Database?.User is null
            ? Strings.Format(nameof(Strings.Title_NewUser), AppServices.Info.Title)
            : Strings.Format(nameof(Strings.Title_UserSettings), AppServices.Info.Title);

      /// <summary>
      /// The stored value when it already shows as <paramref name="picked"/> (an empty
      /// one shows as System or the default accent), so saving other settings records
      /// no change nobody made; otherwise <paramref name="picked"/>.
      /// </summary>
      private static string _keptOrPicked(string stored, string picked, Func<string?, string> shownAs)
         => string.Equals(shownAs(stored), picked, StringComparison.OrdinalIgnoreCase) ? stored : picked;
   }
}
