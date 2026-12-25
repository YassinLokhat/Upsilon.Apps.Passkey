using System.ComponentModel;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Utils;
using Upsilon.Apps.Passkey.Utils.LeakFilter;

namespace UnitTests.Presentation
{
   /// <summary>
   /// App settings editor and the offline leak-filter update service. Only the
   /// local paths run here (file absent, already built, corrupt): nothing that
   /// would download the HIBP corpus.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class AppSettingsOfflineLeakFilterTests
   {
      private string _root = string.Empty;
      private string _filterPath = string.Empty;
      private RecordingLog _log = new();

      public TestContext TestContext { get; set; } = null!;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         _root = Path.Join(Path.GetTempPath(), "passkey-appsettings-" + Guid.NewGuid().ToString("n"));
         _ = Directory.CreateDirectory(_root);
         _filterPath = Path.Join(_root, "pwned-ntlm.pkbf");

         _log = new RecordingLog();
         AppServices.Log = _log;
         AppServices.Paths = new FakeAppPaths(_root) { OfflineLeakFilterPath = _filterPath };
         AppServices.Settings = new JsonAppSettingsStore(AppServices.Paths);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _ = AppServices.OfflineLeakFilterUpdate.WaitForIdle(TimeSpan.FromSeconds(10));
         ViewModelTestServices.Reset();
         try
         {
            Directory.Delete(_root, recursive: true);
         }
         catch (IOException ex)
         {
            // A leftover temp folder must not fail the test; leave a trace instead.
            TestContext.WriteLine($"Could not delete '{_root}': {ex.Message}");
         }
      }

      [TestMethod]
      /*
       * Editing then saving writes the store; Reset restores the defaults; both
       * close the view. Out-of-range values are clamped and a missing folder
       * falls back to the default.
      */
      public void Case01_SaveAndReset_PersistAndClose()
      {
         using AppSettingsViewModel vm = new();
         int closed = 0;
         vm.CloseRequested += (_, _) => closed++;
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         _ = vm.SupportsOfflineLeakFilter.Should().BeTrue();
         _ = vm.SupportsFileSystemPaths.Should().BeTrue();
         _ = vm.LeakFilterQualityOptions.Should().NotBeEmpty();
         _ = vm.OfflineLeakFilterIdle.Should().BeTrue();
         _ = vm.OfflineLeakFilterProgress.Should().BeEmpty();

         vm.DefaultDatabaseDirectory = Path.Join(_root, "does-not-exist");
         _ = vm.DefaultDatabaseDirectory.Should().Be(AppServices.Settings!.CreateDefault().DefaultDatabaseDirectory);
         vm.DefaultDatabaseDirectory = _root;
         vm.LoginIdleTimeoutSeconds = -5;
         _ = vm.LoginIdleTimeoutSeconds.Should().Be(0);
         vm.BackgroundLockSeconds = 12;
         vm.OfflineLeakFilterAutoUpdateFrequency = -1;
         _ = vm.OfflineLeakFilterAutoUpdateFrequency.Should().Be(0);
         vm.SelectedLeakFilterQuality = null!;
         vm.SelectedLeakFilterQuality = vm.LeakFilterQualityOptions[^1];

         vm.SaveCommand.Execute(null);
         _ = closed.Should().Be(1);
         AppSettings saved = AppServices.Settings.Current;
         _ = saved.DefaultDatabaseDirectory.Should().Be(_root);
         _ = saved.BackgroundLockSeconds.Should().Be(12);
         _ = saved.LocalLeakDatabaseQuality.Should().Be(vm.LeakFilterQualityOptions[^1].Code);
         _ = File.Exists(AppServices.Settings.ConfigFilePath).Should().BeTrue();

         vm.ResetCommand.Execute(null);
         _ = closed.Should().Be(2);
         _ = AppServices.Settings.Current.BackgroundLockSeconds.Should().Be(AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);
         _ = vm.BackgroundLockSeconds.Should().Be(AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);

         changed.Clear();
         vm.OnLanguageChanged();
         _ = changed.Should().Contain([nameof(vm.LeakFilterQualityOptions), nameof(vm.OfflineLeakFilterBuildButtonText)]);
      }

      [TestMethod]
      /*
       * Browsing applies the picked folder and ignores a cancelled pick or a
       * missing dialog service.
      */
      public async Task Case02_Browse_AppliesThePickedFolder()
      {
         using AppSettingsViewModel vm = new();
         string picked = Directory.CreateDirectory(Path.Join(_root, "picked")).FullName;

         await vm.BrowseCommand.ExecuteAsync(null);
         _ = vm.DefaultDatabaseDirectory.Should().NotBe(picked);

         ViewModelTestServices.Dialogs.BrowseFolderAnswer = picked;
         await vm.BrowseCommand.ExecuteAsync(null);
         _ = vm.DefaultDatabaseDirectory.Should().Be(picked);

         AppServices.Dialogs = null;
         await vm.BrowseDefaultDirectoryAsync();
         await vm.BuildOfflineLeakFilterAsync();
         await vm.DeleteOfflineLeakFilterAsync();
      }

      [TestMethod]
      /*
       * Status reflects an absent / present / disabled filter; enabling and
       * disabling applies at once and ignores echoes of the stored value.
      */
      public void Case03_FilterStatusAndSwitch_FollowTheFile()
      {
         using AppSettingsViewModel vm = new();
         _ = vm.OfflineLeakFilterStatus.Should().Be(Upsilon.Apps.Passkey.GUI.Presentation.Localization.Strings.Msg_OfflineLeakFileAbsent);

         File.WriteAllBytes(_filterPath, new byte[2048]);
         vm.RefreshOfflineLeakFilterStatus();
         string enabledStatus = vm.OfflineLeakFilterStatus;
         _ = enabledStatus.Should().NotBe(Upsilon.Apps.Passkey.GUI.Presentation.Localization.Strings.Msg_OfflineLeakFileAbsent);

         bool initial = AppServices.Settings!.Current.LeakFilterConfig.Enabled;
         vm.ApplyOfflineLeakFilterEnabled(initial);
         vm.ApplyOfflineLeakFilterEnabled(!initial);
         _ = AppServices.Settings.Current.LeakFilterConfig.Enabled.Should().Be(!initial);
         _ = vm.OfflineLeakFilterEnabled.Should().Be(!initial);
         _ = vm.OfflineLeakFilterStatus.Should().NotBe(enabledStatus);
         _ = vm.OfflineLeakFilterAutoUpdateEditable.Should().Be(!initial);
         vm.ApplyOfflineLeakFilterEnabled(initial);
         _ = vm.OfflineLeakFilterStatus.Should().Be(enabledStatus);
      }

      [TestMethod]
      /*
       * Deleting: nothing to delete is reported; a declined confirmation keeps
       * the file; a confirmed one removes the filter and its sidecar.
      */
      public async Task Case04_DeleteFilter_AsksThenRemovesFiles()
      {
         using AppSettingsViewModel vm = new();
         await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = ViewModelTestServices.Dialogs.Infos.Should().ContainSingle();

         File.WriteAllBytes(_filterPath, new byte[16]);
         string sidecar = HibpBloomBuilder.GetRangeStatePath(_filterPath);
         File.WriteAllBytes(sidecar, new byte[16]);

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = File.Exists(_filterPath).Should().BeTrue();

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = File.Exists(_filterPath).Should().BeFalse();
         _ = File.Exists(sidecar).Should().BeFalse();
      }

      [TestMethod]
      /*
       * Building: a declined confirmation starts nothing; a filter that appears
       * before the run (BuildIfMissing) is reported as already up to date and
       * the switch is turned on.
      */
      public async Task Case05_Build_DeclinedOrAlreadyPresent()
      {
         using AppSettingsViewModel vm = new();
         AppServices.Settings!.Current.LeakFilterConfig.Enabled = false;
         vm.RefreshOfflineLeakFilterStatus();

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         await vm.BuildOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = AppServices.OfflineLeakFilterUpdate.LatestResult.Should().BeNull();

         // The user confirms; the file shows up before the run starts, so the
         // build is skipped instead of downloading anything.
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         ViewModelTestServices.Dialogs.Confirming = () => File.WriteAllBytes(_filterPath, new byte[16]);
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
         await vm.BuildOfflineLeakFilterCommand.ExecuteAsync(null);

         _ = AppServices.OfflineLeakFilterUpdate.LatestResult!.Value.Skipped.Should().BeTrue();
         _ = vm.OfflineLeakFilterProgress.Should().Be(Upsilon.Apps.Passkey.GUI.Presentation.Localization.Strings.Msg_OfflineLeakAlreadyUpToDate);
         _ = vm.OfflineLeakFilterEnabled.Should().BeTrue();
         _ = vm.OfflineLeakFilterBusy.Should().BeFalse();
         _ = changed.Should().Contain([nameof(vm.OfflineLeakFilterBusy), nameof(vm.OfflineLeakFilterIdle), nameof(vm.OfflineLeakFilterBuildButtonText)]);

         // A filter that cannot be sized for the selected quality asks for a rebuild.
         ViewModelTestServices.Dialogs.Confirming = null;
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         await vm.BuildOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(3);
      }

      [TestMethod]
      /*
       * Without offline-filter support every filter action is a no-op.
      */
      public async Task Case06_HostWithoutOfflineFilter_IgnoresFilterActions()
      {
         AppServices.Capabilities = HostCapabilities.Mobile;
         using AppSettingsViewModel vm = new();
         File.WriteAllBytes(_filterPath, new byte[16]);
         vm.RefreshOfflineLeakFilterStatus();

         _ = vm.SupportsOfflineLeakFilter.Should().BeFalse();
         _ = vm.OfflineLeakFilterStatus.Should().Be(Upsilon.Apps.Passkey.GUI.Presentation.Localization.Strings.Msg_OfflineLeakFileAbsent);
         vm.ApplyOfflineLeakFilterEnabled(!AppServices.Settings!.Current.LeakFilterConfig.Enabled);
         await vm.BuildOfflineLeakFilterAsync();
         await vm.DeleteOfflineLeakFilterAsync();
         _ = File.Exists(_filterPath).Should().BeTrue();
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * The service reports a skipped build, refuses an update of a missing
       * file, and records cancellation; idle waits return at once.
      */
      public async Task Case07_UpdateService_RunsLocalPaths()
      {
         OfflineLeakFilterUpdateService service = AppServices.OfflineLeakFilterUpdate;
         int busyChanges = 0;
         int progressChanges = 0;
         service.BusyChanged += (_, _) => busyChanges++;
         service.ProgressChanged += (_, _) => progressChanges++;

         _ = service.IsBusy.Should().BeFalse();
         _ = service.IsCancellationRequested.Should().BeFalse();
         _ = service.WaitUntilIdle(TimeSpan.FromSeconds(1)).Should().BeTrue();
         _ = service.WaitForIdle(TimeSpan.FromSeconds(1)).Should().BeTrue();
         service.Cancel();
         service.ContinueThroughExit = true;
         _ = service.ContinueThroughExit.Should().BeTrue();

         Func<Task> updateMissing = () => service.RunAsync(HibpBloomBuildMode.Update);
         _ = await updateMissing.Should().ThrowAsync<FileNotFoundException>();
         _ = service.WasCancelled.Should().BeFalse();
         _ = service.LatestResult.Should().BeNull();

         File.WriteAllBytes(_filterPath, new byte[16]);
         ManualProgress progress = new();
         HibpBloomBuildResult? result = await service.RunAsync(HibpBloomBuildMode.BuildIfMissing, progress);
         _ = result!.Value.Skipped.Should().BeTrue();
         _ = service.LatestResult.Should().Be(result);
         _ = SpinWait.SpinUntil(() => progress.Reports > 0 && service.LatestProgress is not null, TimeSpan.FromSeconds(5)).Should().BeTrue();
         _ = progressChanges.Should().BeGreaterThan(0);

         using CancellationTokenSource cancelled = new();
         cancelled.Cancel();
         File.Delete(_filterPath);
         Func<Task> cancelledBuild = () => service.RunAsync(HibpBloomBuildMode.Rebuild, cancellationToken: cancelled.Token);
         _ = await cancelledBuild.Should().ThrowAsync<OperationCanceledException>();
         _ = service.WasCancelled.Should().BeTrue();
         _ = busyChanges.Should().Be(6);
      }

      [TestMethod]
      /*
       * Auto-update starts only when enabled, scheduled, present, stale and
       * backed by a range sidecar; a corrupt filter is logged, never rebuilt.
      */
      public void Case08_AutoUpdate_OnlyRefreshesAStaleFilterWithSidecar()
      {
         OfflineLeakFilterUpdateService service = AppServices.OfflineLeakFilterUpdate;
         LeakFilterConfig config = AppServices.Settings!.Current.LeakFilterConfig;

         config.Enabled = false;
         service.TryStartAutoUpdate();
         config.Enabled = true;
         config.AutoUpdateFrequency = 0;
         service.TryStartAutoUpdate();
         config.AutoUpdateFrequency = 1;
         service.TryStartAutoUpdate();

         File.WriteAllBytes(_filterPath, new byte[64]);
         service.TryStartAutoUpdate();
         _ = _log.Messages.Should().BeEmpty("a fresh filter is not refreshed");

         File.SetLastWriteTimeUtc(_filterPath, DateTime.UtcNow.AddDays(-30));
         service.TryStartAutoUpdate();
         _ = _log.Messages.Should().ContainSingle(m => m.Contains("sidecar missing", StringComparison.Ordinal));

         File.WriteAllBytes(HibpBloomBuilder.GetRangeStatePath(_filterPath), new byte[64]);
         File.SetLastWriteTimeUtc(_filterPath, DateTime.UtcNow.AddDays(-30));
         service.TryStartAutoUpdate();
         _ = SpinWait.SpinUntil(() => _log.Messages.Any(m => m.StartsWith("ERROR", StringComparison.Ordinal) || m.Contains("skipped (already", StringComparison.Ordinal)), TimeSpan.FromSeconds(30)).Should().BeTrue();
         _ = service.WaitUntilIdle(TimeSpan.FromSeconds(10)).Should().BeTrue();
         _ = File.Exists(_filterPath).Should().BeTrue("auto-update never deletes or rebuilds the filter");
      }

      [TestMethod]
      /*
       * A running build or update detaches the filter. The alert about a missing filter
       * waits for its end.
      */
      public async Task Case09_RunningUpdate_HidesTheMissingFilterAlert()
      {
         File.WriteAllBytes(_filterPath, new byte[16]);
         OfflineLeakFilterUpdateService service = AppServices.OfflineLeakFilterUpdate;
         AlertBroker alerts = AppServices.Session.Alerts;
         List<int> shown = [];
         service.BusyChanged += (_, _) =>
         {
            alerts.RefreshHostAlerts();
            shown.Add(alerts.GetAllAlerts(AlertKinds.HostSecuritySettings).Count);
         };

         _ = await service.RunAsync(HibpBloomBuildMode.BuildIfMissing);

         _ = shown.Should().Equal(0, 1);
      }

      [TestMethod]
      /*
       * The button that builds then cancels, while the command that builds still runs. It is
       * pressed when the build reads the settings, before any file or download. The folder of
       * the filter cannot be created: a build that went further would fail there.
      */
      public async Task Case10_BuildButton_CancelsTheBuildThatRuns()
      {
         string file = Path.Join(_root, "file");
         File.WriteAllBytes(file, []);
         AppServices.Paths = new FakeAppPaths(_root) { OfflineLeakFilterPath = Path.Join(file, "pwned-ntlm.pkbf") };
         WatchedStore store = new(new JsonAppSettingsStore(AppServices.Paths));
         AppServices.Settings = store;
         OfflineLeakFilterUpdateService update = AppServices.OfflineLeakFilterUpdate;
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         using AppSettingsViewModel vm = new();
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
         _ = vm.OfflineLeakFilterBuildButtonCommand.Should().BeSameAs(vm.BuildOfflineLeakFilterCommand);

         string textWhileBuilding = string.Empty;
         bool cancelled = false;
         store.Reading = () =>
         {
            if (!update.IsBusy)
            {
               return;
            }

            store.Reading = null;
            textWhileBuilding = vm.OfflineLeakFilterBuildButtonText;
            vm.OfflineLeakFilterBuildButtonCommand.Execute(null);
            cancelled = update.IsCancellationRequested;

            // Ends the build here, whatever the button did.
            throw new OperationCanceledException();
         };

         await ((AsyncRelayCommand)vm.OfflineLeakFilterBuildButtonCommand).ExecuteAsync(null);

         _ = textWhileBuilding.Should().Be(Strings.Button_Cancel);
         _ = cancelled.Should().BeTrue();
         _ = vm.OfflineLeakFilterBusy.Should().BeFalse();
         _ = vm.OfflineLeakFilterProgress.Should().Be(Strings.Msg_OfflineLeakBuildCancelled);
         _ = vm.OfflineLeakFilterBuildButtonCommand.Should().BeSameAs(vm.BuildOfflineLeakFilterCommand);
         _ = changed.Should().Contain(nameof(vm.OfflineLeakFilterBuildButtonCommand));

         // Nothing runs any more: nothing to cancel, and the message stays as it is.
         vm.OfflineLeakFilterProgress = string.Empty;
         _ = vm.CancelOfflineLeakFilterCommand.CanExecute(null).Should().BeFalse();
         vm.CancelOfflineLeakFilterCommand.Execute(null);
         _ = vm.OfflineLeakFilterProgress.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * What an interrupted build left can be deleted, even when no build was ever
       * complete: the partial file is as big as the whole filter.
      */
      public async Task Case11_DeleteFilter_RemovesAnInterruptedBuild()
      {
         string[] interrupted = await _interruptBuildAsync();
         using AppSettingsViewModel vm = new();
         vm.OfflineLeakFilterProgress = Strings.Msg_OfflineLeakBuildCancelled;

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = interrupted.Should().OnlyContain(file => File.Exists(file));

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = interrupted.Should().NotContain(file => File.Exists(file));
         _ = vm.OfflineLeakFilterProgress.Should().BeEmpty();
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(2);
         _ = ViewModelTestServices.Dialogs.Infos.Should().BeEmpty();

         await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = ViewModelTestServices.Dialogs.Infos.Should().ContainSingle("nothing is left");
      }

      [TestMethod]
      /*
       * Windows does not delete a file that another copy of the application uses. The user is
       * told, nothing is lost, and the filter is loaded again. Elsewhere, an open file can go.
      */
      public async Task Case12_DeleteFilterInUse_IsReported()
      {
         string[] interrupted = await _interruptBuildAsync();
         string[] files = [_filterPath, HibpBloomBuilder.GetRangeStatePath(_filterPath)];
         File.Move(interrupted[0], files[0]);
         File.Move(interrupted[1], files[1]);

         LeakFilterConfig config = AppServices.Settings!.Current.LeakFilterConfig;
         PasswordFactory factory = new(config);
         AppServices.PasswordFactory = factory;
         _ = factory.HasLocalFilter.Should().BeTrue();
         using AppSettingsViewModel vm = new();
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;

         using (ILocalLeakFilter? otherCopy = config.TryOpenConfiguredFilter())
         {
            _ = otherCopy.Should().NotBeNull();
            await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         }

         bool refused = OperatingSystem.IsWindows();
         _ = ViewModelTestServices.Dialogs.Warnings.Should().HaveCount(refused ? 1 : 0);
         _ = files.Select(File.Exists).Should().Equal(refused, refused);
         _ = factory.HasLocalFilter.Should().Be(refused);

         await vm.DeleteOfflineLeakFilterCommand.ExecuteAsync(null);
         _ = files.Should().NotContain(file => File.Exists(file));
         _ = factory.HasLocalFilter.Should().BeFalse();
      }

      /// <summary>
      /// Leaves what a cancelled build leaves: the partial filter, tiny here, and its sidecar.
      /// It is cancelled before its first request.
      /// </summary>
      private async Task<string[]> _interruptBuildAsync()
      {
         Func<Task> build = () => HibpBloomBuilder.RunAsync(
            _filterPath,
            HibpBloomBuildMode.BuildIfMissing,
            capacity: 1_000,
            maxDegreeOfParallelism: 1,
            cancellationToken: new CancellationToken(canceled: true));
         _ = await build.Should().ThrowAsync<OperationCanceledException>();

         string partial = HibpBloomBuilder.GetBuildingPath(_filterPath);
         string[] files = [partial, HibpBloomBuilder.GetRangeStatePath(partial)];
         _ = files.Should().OnlyContain(file => File.Exists(file));
         return files;
      }

      /// <summary>Runs <see cref="Reading"/> each time the settings are read.</summary>
      private sealed class WatchedStore(IAppSettingsStore store) : IAppSettingsStore
      {
         public Action? Reading { get; set; }

         public AppSettings Current
         {
            get
            {
               Reading?.Invoke();
               return store.Current;
            }
            set => store.Current = value;
         }

         public string ConfigFilePath => store.ConfigFilePath;

         public bool Load() => store.Load();

         public void Save() => store.Save();

         public AppSettings CreateDefault() => store.CreateDefault();
      }

      private sealed class ManualProgress : IProgress<HibpBloomBuildProgress>
      {
         private int _reports;

         public int Reports => Volatile.Read(ref _reports);

         public void Report(HibpBloomBuildProgress value) => Interlocked.Increment(ref _reports);
      }
   }
}
