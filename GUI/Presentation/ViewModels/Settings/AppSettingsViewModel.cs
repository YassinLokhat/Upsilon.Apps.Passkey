using System.Globalization;
using System.Security;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using System.Net.Http;
using Upsilon.Apps.Passkey.Utils;
using Upsilon.Apps.Passkey.Utils.LeakFilter;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings
{
   /// <summary>
   /// Application settings. Edits stay in this ViewModel until <see cref="Save"/>,
   /// so closing without saving changes nothing (including the login idle timeout).
   /// The offline leak filter section is only meaningful when
   /// <see cref="IHostCapabilities.SupportsOfflineLeakFilter"/> is set.
   /// </summary>
   internal sealed class AppSettingsViewModel : ObservableObject, IDialogViewModel<bool>, ILanguageRefreshable, IDisposable
   {
      public AppSettingsViewModel()
      {
         _loadFrom(_store.Current);
         RefreshOfflineLeakFilterStatus();

         SaveCommand = new AsyncRelayCommand(() => _closeAfterAsync(Save), () => OfflineLeakFilterIdle);
         ResetCommand = new AsyncRelayCommand(() => _closeAfterAsync(Reset), () => OfflineLeakFilterIdle);
         BrowseCommand = new AsyncRelayCommand(BrowseDefaultDirectoryAsync, () => OfflineLeakFilterIdle && (SupportsFileSystemPaths || _folders is not null));
         BuildOfflineLeakFilterCommand = new AsyncRelayCommand(BuildOfflineLeakFilterAsync, () => OfflineLeakFilterIdle && SupportsOfflineLeakFilter);
         CancelOfflineLeakFilterCommand = new RelayCommand(CancelOfflineLeakFilter, () => OfflineLeakFilterBusy);
         DeleteOfflineLeakFilterCommand = new AsyncRelayCommand(DeleteOfflineLeakFilterAsync, () => OfflineLeakFilterIdle && SupportsOfflineLeakFilter);

         if (SupportsOfflineLeakFilter)
         {
            OfflineLeakFilterUpdateService update = AppServices.OfflineLeakFilterUpdate;
            update.BusyChanged += _onUpdateBusyChanged;
            update.ProgressChanged += _onUpdateProgressChanged;
            _syncBusyFromService();
            _applyProgressFromService();
         }
      }

      public AsyncRelayCommand SaveCommand { get; }
      public AsyncRelayCommand ResetCommand { get; }
      public AsyncRelayCommand BrowseCommand { get; }
      public AsyncRelayCommand BuildOfflineLeakFilterCommand { get; }
      public RelayCommand CancelOfflineLeakFilterCommand { get; }
      public AsyncRelayCommand DeleteOfflineLeakFilterCommand { get; }

      /// <summary>Raised after Save or Reset so the host closes the settings view.</summary>
      public event EventHandler? CloseRequested;

      /// <summary>Always <c>true</c>: the settings were shown, saved or not.</summary>
      public bool Result => true;

      private static IAppSettingsStore _store
         => AppServices.Settings ?? throw new InvalidOperationException("No application settings store registered.");

      private static FolderVaults? _folders => AppServices.FolderVaults;

      public bool SupportsOfflineLeakFilter { get; } = AppServices.Capabilities.SupportsOfflineLeakFilter;

      public bool SupportsFileSystemPaths { get; } = AppServices.Capabilities.SupportsFileSystemPaths;

      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      } = Strings.Format(nameof(Strings.Title_AppSettings), AppServices.Info.Title);

      /// <summary>
      /// Where the vaults are looked up and created: a path, or the address of a folder of the
      /// user (<see cref="DefaultFolderLabel"/> is then what to show).
      /// </summary>
      public string DefaultDatabaseDirectory
      {
         get;
         set
         {
            // Only a path can be checked here.
            if (SupportsFileSystemPaths && !Directory.Exists(value))
            {
               value = _store.CreateDefault().DefaultDatabaseDirectory;
            }

            if (SetProperty(ref field, value))
            {
               _ = _showFolderAsync(value);
            }
         }
      } = string.Empty;

      /// <summary>The path, or the own name of the folder; empty while it is not known, or none was chosen.</summary>
      public string DefaultFolderLabel
      {
         get;
         private set => SetProperty(ref field, value);
      } = string.Empty;

      /// <summary>Seconds of login-screen inactivity before credentials reset; <c>0</c> disables it.</summary>
      public int LoginIdleTimeoutSeconds
      {
         get;
         set => SetProperty(ref field, Math.Max(0, value));
      }

      /// <summary>Only hosts that report background/resume transitions can honour it.</summary>
      public bool SupportsBackgroundLock { get; } = AppServices.Lifecycle is not null;

      /// <summary>
      /// Seconds in the background before an open vault closes on resume, at most
      /// <see cref="AppSettings.MAX_BACKGROUND_LOCK_SECONDS"/>; <c>0</c> closes it on every return.
      /// </summary>
      public int BackgroundLockSeconds
      {
         get;
         set => SetProperty(ref field, Math.Clamp(value, 0, AppSettings.MAX_BACKGROUND_LOCK_SECONDS));
      } = AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS;

      public bool OfflineLeakFilterEnabled
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               OnPropertyChanged(nameof(OfflineLeakFilterAutoUpdateEditable));
            }
         }
      }

      public int OfflineLeakFilterAutoUpdateFrequency
      {
         get;
         set => SetProperty(ref field, Math.Max(0, value));
      }

      public IReadOnlyList<LeakFilterQualityOption> LeakFilterQualityOptions
      {
         get;
         private set => SetProperty(ref field, value);
      } = _qualityOptions();

      public LeakFilterQualityOption SelectedLeakFilterQuality
      {
         get;
         set
         {
            if (value is not null)
            {
               _ = SetProperty(ref field, value);
            }
         }
      } = _qualityOptionOrDefault(null);

      public bool OfflineLeakFilterAutoUpdateEditable
         => OfflineLeakFilterEnabled && OfflineLeakFilterIdle;

      public string OfflineLeakFilterStatus
      {
         get;
         set => SetProperty(ref field, value);
      } = Strings.Msg_OfflineLeakStatusUnknown;

      public bool OfflineLeakFilterBusy
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               OnPropertyChanged(nameof(OfflineLeakFilterIdle));
               OnPropertyChanged(nameof(OfflineLeakFilterBuildButtonText));
               OnPropertyChanged(nameof(OfflineLeakFilterBuildButtonCommand));
               OnPropertyChanged(nameof(OfflineLeakFilterAutoUpdateEditable));
               SaveCommand?.RaiseCanExecuteChanged();
               ResetCommand?.RaiseCanExecuteChanged();
               BrowseCommand?.RaiseCanExecuteChanged();
               BuildOfflineLeakFilterCommand?.RaiseCanExecuteChanged();
               CancelOfflineLeakFilterCommand?.RaiseCanExecuteChanged();
               DeleteOfflineLeakFilterCommand?.RaiseCanExecuteChanged();
            }
         }
      }

      public bool OfflineLeakFilterIdle => !OfflineLeakFilterBusy;

      public string OfflineLeakFilterBuildButtonText
         => OfflineLeakFilterBusy ? Strings.Button_Cancel : Strings.Label_BuildUpdate;

      /// <summary>
      /// What the button that shows <see cref="OfflineLeakFilterBuildButtonText"/> runs.
      /// Two commands: the one that builds refuses to run again until the build ends, so it
      /// cannot cancel it.
      /// </summary>
      public ICommand OfflineLeakFilterBuildButtonCommand
         => OfflineLeakFilterBusy ? CancelOfflineLeakFilterCommand : BuildOfflineLeakFilterCommand;

      public string OfflineLeakFilterProgress
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public void OnLanguageChanged()
      {
         string qualityCode = SelectedLeakFilterQuality.Code;
         Title = Strings.Format(nameof(Strings.Title_AppSettings), AppServices.Info.Title);
         LeakFilterQualityOptions = _qualityOptions();
         SelectedLeakFilterQuality = _qualityOptionOrDefault(qualityCode);
         OnPropertyChanged(nameof(OfflineLeakFilterBuildButtonText));
         RefreshOfflineLeakFilterStatus();
      }

      /// <summary>
      /// Writes the edited values to the store, persists them and re-checks the alerts they drive.
      /// They are used from now on, even when they cannot be written: it then throws what
      /// <see cref="IAppSettingsStore.Save"/> does.
      /// </summary>
      public void Save()
      {
         AppSettings settings = _store.Current;
         settings.DefaultDatabaseDirectory = DefaultDatabaseDirectory;
         settings.LoginIdleTimeoutSeconds = LoginIdleTimeoutSeconds;
         settings.BackgroundLockSeconds = BackgroundLockSeconds;
         settings.LocalLeakDatabaseAutoUpdateFrequency = OfflineLeakFilterAutoUpdateFrequency;
         settings.LocalLeakDatabaseQuality = SelectedLeakFilterQuality.Code;
         _persist();
      }

      /// <summary>
      /// The same with the values of a new installation. On hosts that keep the vaults in a
      /// folder, there is none: the user has to pick theirs again, and nothing in it changes.
      /// </summary>
      public void Reset()
      {
         _store.Current = _store.CreateDefault();
         _loadFrom(_store.Current);
         RefreshOfflineLeakFilterStatus();
         _persist();
      }

      public void RefreshOfflineLeakFilterStatus()
      {
         LeakFilterConfig config = _store.Current.LeakFilterConfig;
         OfflineLeakFilterEnabled = config.Enabled;

         string path = config.FilterPath;
         if (!AppServices.Capabilities.SupportsOfflineLeakFilter || !File.Exists(path))
         {
            OfflineLeakFilterStatus = Strings.Msg_OfflineLeakFileAbsent;
            return;
         }

         FileInfo info = new(path);
         double sizeGiB = info.Length / (1024d * 1024d * 1024d);

         // The .pkbf header stamp survives copies, AV scans and restores that move LastWriteTimeUtc.
         DateTime updatedUtc = config.TryGetBuiltUtc(out DateTime builtUtc) ? builtUtc : info.LastWriteTimeUtc;
         string updated = updatedUtc.ToLocalTime().ToString(Strings.Activity_DateTimeFormat, CultureInfo.InvariantCulture);

         OfflineLeakFilterStatus = config.Enabled
            ? Strings.Format(nameof(Strings.Msg_OfflineLeakFilePresent), sizeGiB, updated)
            : Strings.Format(nameof(Strings.Msg_OfflineLeakFilePresentDisabled), sizeGiB, updated);
      }

      public async Task BrowseDefaultDirectoryAsync()
      {
         if (OfflineLeakFilterBusy || AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         string? directory;
         if (_folders is { } folders)
         {
            (directory, string problem) = await VaultFolderPrompt.PickAsync(folders).ConfigureAwait(true);
            if (problem.Length != 0)
            {
               await dialogs.ErrorAsync(problem, Strings.Title_Error).ConfigureAwait(true);
            }
         }
         else
         {
            directory = await dialogs.PickBrowseFolderAsync(Strings.Title_BrowseDatabaseDirectory, DefaultDatabaseDirectory).ConfigureAwait(true);
         }

         if (directory is not null)
         {
            DefaultDatabaseDirectory = directory;
         }
      }

      /// <summary>
      /// Applies the offline filter switch immediately: turning it on also allows
      /// background refreshes, turning it off makes a later enable an explicit choice again.
      /// Does nothing when the stored value already matches, so binding echoes are harmless.
      /// </summary>
      public void ApplyOfflineLeakFilterEnabled(bool enabled)
      {
         if (OfflineLeakFilterBusy || !SupportsOfflineLeakFilter)
         {
            return;
         }

         LeakFilterConfig config = _store.Current.LeakFilterConfig;
         if (config.Enabled == enabled)
         {
            return;
         }

         config.Enabled = enabled;
         if (AppServices.PasswordFactory is PasswordFactory factory)
         {
            factory.ReloadLocalFilter(config);
         }

         RefreshOfflineLeakFilterStatus();
         _refreshAlerts();
      }

      public async Task BuildOfflineLeakFilterAsync()
      {
         if (OfflineLeakFilterBusy || !SupportsOfflineLeakFilter || AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         // The build sizes the filter from the quality the user sees, even before Save.
         AppSettings settings = _store.Current;
         settings.LocalLeakDatabaseQuality = SelectedLeakFilterQuality.Code;
         LeakFilterConfig config = settings.LeakFilterConfig;
         double approxGiB = LeakFilterQuality.ApproximateSizeGiB(config.FalsePositiveRate);

         // Without the .ranges sidecar, or after a quality change, an update cannot be incremental.
         bool hasFilter = File.Exists(config.FilterPath);
         bool hasSidecar = hasFilter && File.Exists(HibpBloomBuilder.GetRangeStatePath(config.FilterPath));
         bool sizingMatches = hasFilter && LeakFilterQuality.FileSizingMatches(config.FilterPath, BloomSizing.DefaultCapacity, config.FalsePositiveRate);

         (HibpBloomBuildMode mode, string message, string title) = (hasFilter, hasSidecar && sizingMatches, sizingMatches) switch
         {
            (false, _, _) => (HibpBloomBuildMode.BuildIfMissing, Strings.Format(nameof(Strings.Msg_BuildOfflineLeakDatabase), approxGiB), Strings.Title_BuildOfflineLeakDatabase),
            (true, true, _) => (HibpBloomBuildMode.Update, Strings.Msg_UpdateOfflineLeakDatabase, Strings.Title_UpdateOfflineLeakDatabase),
            (true, false, false) => (HibpBloomBuildMode.Rebuild, Strings.Format(nameof(Strings.Msg_RebuildOfflineLeakDatabaseQuality), approxGiB), Strings.Title_RebuildOfflineLeakDatabaseQuality),
            _ => (HibpBloomBuildMode.Rebuild, Strings.Format(nameof(Strings.Msg_BuildOfflineLeakDatabase), approxGiB), Strings.Title_BuildOfflineLeakDatabase),
         };

         if (await dialogs.ConfirmAsync(message, title).ConfigureAwait(true) != DialogResult.Yes)
         {
            return;
         }

         OfflineLeakFilterBusy = true;
         OfflineLeakFilterProgress = Strings.Msg_OfflineLeakBuildStarting;
         try
         {
            HibpBloomBuildResult? result = await AppServices.OfflineLeakFilterUpdate.RunAsync(mode, progress: null, CancellationToken.None).ConfigureAwait(true);
            if (result is null)
            {
               _syncBusyFromService();
               _applyProgressFromService();
               return;
            }

            config.Enabled = true;
            OfflineLeakFilterEnabled = true;

            // After a full build, refresh automatically so later startups avoid another multi-GiB download.
            if (!result.Value.Skipped && !result.Value.IsRefresh)
            {
               config.AutoUpdateFrequency = OfflineLeakFilterAutoUpdateFrequency = 7;
               _store.Save();
            }

            OfflineLeakFilterProgress = _completionMessage(result.Value);
         }
         catch (OperationCanceledException)
         {
            OfflineLeakFilterProgress = Strings.Msg_OfflineLeakBuildCancelled;
         }
         // Hours of downloading and writing: transport, disk or corruption failures become a warning.
         catch (Exception ex)
            when (ex is ArgumentException
            or HibpBloomCorruptException
            or HttpRequestException
            or IOException
            or InvalidDataException
            or UnauthorizedAccessException)
         {
            await dialogs.WarnAsync(Strings.Format(nameof(Strings.Msg_OfflineLeakBuildFailed), ErrorText.Describe(ex)), Strings.Title_BuildFailed).ConfigureAwait(true);
            OfflineLeakFilterProgress = Strings.Msg_BuildFailed;
         }
         finally
         {
            _syncBusyFromService();
            _refreshAlerts();
         }
      }

      /// <summary>Stops the build or the update that runs, automatic ones included.</summary>
      public void CancelOfflineLeakFilter()
      {
         if (OfflineLeakFilterBusy)
         {
            AppServices.OfflineLeakFilterUpdate.Cancel();
            OfflineLeakFilterProgress = Strings.Msg_OfflineLeakBuildCancelled;
         }
      }

      public async Task DeleteOfflineLeakFilterAsync()
      {
         if (OfflineLeakFilterBusy || !SupportsOfflineLeakFilter || AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         // An interrupted build counts too: its partial file is as big as a complete one.
         LeakFilterConfig config = _store.Current.LeakFilterConfig;
         if (!File.Exists(config.FilterPath) && !File.Exists(HibpBloomBuilder.GetBuildingPath(config.FilterPath)))
         {
            await dialogs.InfoAsync(Strings.Msg_NoOfflineLeakDatabase, Strings.Title_OfflineLeakDatabase).ConfigureAwait(true);
            return;
         }

         if (await dialogs.ConfirmAsync(Strings.Msg_DeleteOfflineLeakDatabase, Strings.Title_DeleteOfflineLeakDatabase, DialogButtons.YesNo, DialogIcon.Warning).ConfigureAwait(true) != DialogResult.Yes)
         {
            return;
         }

         PasswordFactory? factory = AppServices.PasswordFactory as PasswordFactory;
         factory?.AttachLocalFilter(null);
         try
         {
            _ = config.TryDeleteFilterFile();
            OfflineLeakFilterProgress = string.Empty;
         }
         // Windows refuses while another copy of the application uses the files.
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            factory?.ReloadLocalFilter(config);
            await dialogs.WarnAsync(Strings.Format(nameof(Strings.Msg_OfflineLeakDeleteFailed), ErrorText.Describe(ex)), Strings.Title_DeleteOfflineLeakDatabase).ConfigureAwait(true);
         }

         RefreshOfflineLeakFilterStatus();
         _refreshAlerts();
      }

      public void Dispose()
      {
         OfflineLeakFilterUpdateService update = AppServices.OfflineLeakFilterUpdate;
         update.BusyChanged -= _onUpdateBusyChanged;
         update.ProgressChanged -= _onUpdateProgressChanged;
         CloseRequested = null;
      }

      /// <summary>Calls <see cref="Dispose"/>.</summary>
      public void OnClosed()
         => Dispose();

      // The settings stay on screen when they cannot be written, so that the user can try again.
      private async Task _closeAfterAsync(Action action)
      {
         if (OfflineLeakFilterBusy)
         {
            return;
         }

         try
         {
            action();
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
         {
            AppServices.Log.Error($"App settings save failed: {ErrorText.ForLog(ex)}");
            if (AppServices.Dialogs is { } dialogs)
            {
               await dialogs.ErrorAsync(Strings.Format(nameof(Strings.Msg_AppSettingsSaveFailed), ErrorText.Describe(ex)), Strings.Title_Error).ConfigureAwait(true);
            }

            return;
         }

         CloseRequested?.Invoke(this, EventArgs.Empty);
      }

      private async Task _showFolderAsync(string folder)
      {
         string label = _folders is { } folders && folder.Length != 0
            ? await VaultFolderPrompt.GetNameAsync(folders, folder).ConfigureAwait(true)
            : folder;

         // Unless another one was chosen meanwhile.
         if (DefaultDatabaseDirectory == folder)
         {
            DefaultFolderLabel = label;
         }
      }

      private static void _onUi(Action action)
      {
         if (AppServices.Ui is { } ui)
         {
            ui.Post(action);
         }
         else
         {
            action();
         }
      }

      private void _onUpdateBusyChanged(object? sender, EventArgs e) => _onUi(() =>
      {
         _syncBusyFromService();
         _applyProgressFromService();
      });

      private void _onUpdateProgressChanged(object? sender, EventArgs e) => _onUi(_applyProgressFromService);

      private void _syncBusyFromService()
      {
         OfflineLeakFilterUpdateService update = AppServices.OfflineLeakFilterUpdate;
         OfflineLeakFilterBusy = update.IsBusy;
         if (update.IsBusy)
         {
            return;
         }

         RefreshOfflineLeakFilterStatus();
         if (update.WasCancelled)
         {
            OfflineLeakFilterProgress = Strings.Msg_OfflineLeakBuildCancelled;
         }
         else if (update.LatestResult is { } result)
         {
            OfflineLeakFilterProgress = _completionMessage(result);
         }
      }

      private void _applyProgressFromService()
      {
         OfflineLeakFilterUpdateService update = AppServices.OfflineLeakFilterUpdate;
         if (!update.IsBusy)
         {
            return;
         }

         if (update.IsCancellationRequested)
         {
            OfflineLeakFilterProgress = Strings.Msg_OfflineLeakBuildCancelled;
         }
         else if (update.LatestProgress is { } progress)
         {
            OfflineLeakFilterProgress = _formatProgress(progress);
         }
         else if (string.IsNullOrEmpty(OfflineLeakFilterProgress))
         {
            OfflineLeakFilterProgress = Strings.Msg_OfflineLeakBuildStarting;
         }
      }

      private static void _refreshAlerts()
      {
         AppServices.Session.Database?.RefreshAlerts();
         AppServices.Session.Alerts.RefreshHostAlerts();
      }

      private static double _mebibytes(long bytes) => bytes / (1024.0 * 1024.0);

      private static string _formatProgress(HibpBloomBuildProgress progress)
      {
         if (progress.Skipped)
         {
            return Strings.Msg_OfflineLeakBuildSkipped;
         }

         double pct = 100.0 * progress.CompletedPrefixes / progress.TotalPrefixes;
         return progress.IsRefresh
            ? Strings.Format(nameof(Strings.Msg_OfflineLeakUpdateProgress), pct, progress.CompletedPrefixes, progress.TotalPrefixes, progress.UnchangedPrefixes, progress.ChangedPrefixes, _mebibytes(progress.DownloadedBytes))
            : Strings.Format(nameof(Strings.Msg_OfflineLeakBuildProgress), pct, progress.CompletedPrefixes, progress.TotalPrefixes, progress.InsertedHashes);
      }

      private static string _completionMessage(HibpBloomBuildResult result)
         => result.Skipped
            ? Strings.Msg_OfflineLeakAlreadyUpToDate
            : result.IsRefresh
            ? Strings.Format(nameof(Strings.Msg_OfflineLeakUpdateComplete), result.ChangedPrefixes, result.UnchangedPrefixes, _mebibytes(result.DownloadedBytes))
            : Strings.Format(nameof(Strings.Msg_OfflineLeakBuildComplete), result.InsertedCount);

      private void _loadFrom(AppSettings settings)
      {
         DefaultDatabaseDirectory = settings.DefaultDatabaseDirectory;
         LoginIdleTimeoutSeconds = settings.LoginIdleTimeoutSeconds;
         BackgroundLockSeconds = settings.BackgroundLockSeconds;
         OfflineLeakFilterAutoUpdateFrequency = settings.LocalLeakDatabaseAutoUpdateFrequency;
         LeakFilterQualityOptions = _qualityOptions();
         SelectedLeakFilterQuality = _qualityOptionOrDefault(settings.LocalLeakDatabaseQuality);
      }

      private static void _persist()
      {
         try
         {
            _store.Save();
         }
         finally
         {
            // They apply at once, written or not.
            _refreshAlerts();
         }
      }

      private static IReadOnlyList<LeakFilterQualityOption> _qualityOptions()
         =>
         [
            new(LeakFilterQuality.BalancedCode, Strings.Format(nameof(Strings.Label_LeakFilterQuality_Balanced), LeakFilterQuality.ApproximateSizeGiB(LeakFilterQuality.BalancedRate))),
            new(LeakFilterQuality.StrictCode, Strings.Format(nameof(Strings.Label_LeakFilterQuality_Strict), LeakFilterQuality.ApproximateSizeGiB(LeakFilterQuality.StrictRate))),
            new(LeakFilterQuality.ParanoidCode, Strings.Format(nameof(Strings.Label_LeakFilterQuality_Paranoid), LeakFilterQuality.ApproximateSizeGiB(LeakFilterQuality.ParanoidRate))),
         ];

      private static LeakFilterQualityOption _qualityOptionOrDefault(string? code)
      {
         string resolved = LeakFilterQuality.CodeFromRate(LeakFilterQuality.RateFromCode(code));
         return _qualityOptions().First(o => string.Equals(o.Code, resolved, StringComparison.OrdinalIgnoreCase));
      }
   }
}
