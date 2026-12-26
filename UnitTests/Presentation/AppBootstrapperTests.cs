using System.Globalization;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Utils;
using Upsilon.Apps.Passkey.Utils.LeakFilter;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The start every host shares: the settings, the offline filter, and the language
   /// and theme shown until a vault opens.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class AppBootstrapperTests
   {
      private readonly RecordingLog _log = new();
      private readonly RecordingThemePlatform _theme = new();
      private string _root = string.Empty;
      private string _configPath = string.Empty;
      private string _filterPath = string.Empty;

      [TestInitialize]
      public void Initialize()
      {
         _root = Path.Join(Path.GetTempPath(), $"passkey-start-{Guid.NewGuid():N}");
         _configPath = Path.Join(_root, "config.json");
         _filterPath = Path.Join(_root, "pwned-ntlm.pkbf");
         _ = Directory.CreateDirectory(_root);

         LocalizationService.DetectSystemLanguageCode = static () => LocalizationService.DefaultLanguageCode;
         AppServices.Reset();
         AppServices.Log = _log;
         AppServices.Theme = _theme;
         AppServices.Paths = new FakeAppPaths(_root) { OfflineLeakFilterPath = _filterPath };
      }

      [TestCleanup]
      public void Cleanup()
      {
         _ = AppBootstrapper.TryConsumeConfigLoadError();
         LocalizationService.DetectSystemLanguageCode = static () => LocalizationService.DefaultLanguageCode;
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         AppServices.Reset();
         Directory.Delete(_root, recursive: true);
      }

      [TestMethod]
      public void Case01_FirstLaunch_WritesTheDefaultsWithoutAWarning()
      {
         AppBootstrapper.Start();

         _ = File.Exists(_configPath).Should().BeTrue();
         _ = AppServices.Settings!.Current.DefaultDatabaseDirectory.Should().Be(_root);
         _ = AppBootstrapper.TryConsumeConfigLoadError().Should().BeFalse();
      }

      [TestMethod]
      public void Case02_ConfigFile_IsLoaded()
      {
         File.WriteAllText(_configPath, """{ "LoginIdleTimeoutSeconds": 42 }""");

         AppBootstrapper.Start();

         _ = AppServices.Settings!.Current.LoginIdleTimeoutSeconds.Should().Be(42);
         _ = AppBootstrapper.TryConsumeConfigLoadError().Should().BeFalse();
      }

      [TestMethod]
      /*
       * An invalid config file starts on the defaults. The host shows its warning once,
       * however often it asks.
      */
      public void Case03_InvalidConfigFile_IsReportedOnce()
      {
         File.WriteAllText(_configPath, "{ not json");

         AppBootstrapper.Start();

         _ = AppServices.Settings!.Current.LoginIdleTimeoutSeconds.Should().Be(AppSettings.DEFAULT_LOGIN_IDLE_TIMEOUT_SECONDS);
         _ = AppBootstrapper.TryConsumeConfigLoadError().Should().BeTrue();
         _ = AppBootstrapper.TryConsumeConfigLoadError().Should().BeFalse();
      }

      [TestMethod]
      public void Case04_NoVaultYet_ShowsTheSystemsLanguageAndTheme()
      {
         LocalizationService.DetectSystemLanguageCode = static () => "fr";

         AppBootstrapper.Start();

         _ = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Should().Be("fr");
         _ = _theme.Themes.Should().Equal(ThemePreferences.SystemCode);
         _ = _theme.Accents.Should().Equal(AccentPreferences.DefaultCode);
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The filter follows the config that was just loaded. Its file cannot be opened
       * here: when enabled, the factory then keeps the filter it already has.
      */
      public void Case05_OfflineFilter_FollowsTheConfig(bool isEnabled)
      {
         File.WriteAllBytes(_filterPath, new byte[64]);
         File.WriteAllText(_configPath, $$"""{ "LocalLeakDatabaseEnabled": {{(isEnabled ? "true" : "false")}} }""");
         using StubLeakFilter filter = new();
         PasswordFactory factory = new();
         factory.AttachLocalFilter(filter);
         AppServices.PasswordFactory = factory;

         AppBootstrapper.Start();

         _ = factory.HasLocalFilter.Should().Be(isEnabled);
         _ = filter.IsDisposed.Should().Be(!isEnabled);
      }

      [TestMethod]
      /*
       * A filter older than the config allows is due for an update from the start. This
       * one goes no further: an update needs the file that goes with it, missing here.
      */
      public void Case06_OldOfflineFilter_IsCheckedForAnUpdate()
      {
         File.WriteAllBytes(_filterPath, new byte[64]);
         File.SetLastWriteTimeUtc(_filterPath, DateTime.UtcNow.AddDays(-30));

         AppBootstrapper.Start();

         _ = _log.Messages.Should().ContainSingle(m => m.Contains("sidecar missing", StringComparison.Ordinal));
      }

      [TestMethod]
      public void Case07_HostWithItsOwnStore_KeepsIt()
      {
         JsonAppSettingsStore store = new(AppServices.Paths!);
         AppServices.Settings = store;
         AppServices.Paths = null;

         AppBootstrapper.Start();

         _ = AppServices.Settings.Should().BeSameAs(store);
         _ = File.Exists(_configPath).Should().BeTrue("the host's own store is loaded too");
      }

      [TestMethod]
      public void Case08_HostWithoutPaths_Throws()
      {
         AppServices.Paths = null;

         Action start = AppBootstrapper.Start;

         _ = start.Should().Throw<InvalidOperationException>();
      }

      [TestMethod]
      /*
       * Only a host whose app the system can hide has a departure to watch.
       */
      public void Case09_Background_FollowsTheLifecycleOfTheHost()
      {
         AppBootstrapper.Start();
         _ = AppServices.Background.Should().BeNull();

         FakeLifecycle lifecycle = new();
         AppServices.Lifecycle = lifecycle;
         AppBootstrapper.Start();
         int left = 0;
         AppServices.Background!.Leaving += (_, _) => left++;
         lifecycle.Background();
         _ = left.Should().Be(1);

         AppServices.Reset();
         lifecycle.Background();
         _ = left.Should().Be(1);
      }

      [TestMethod]
      /*
       * What an earlier run could not write in the user's folder is sent at the start.
       */
      public async Task Case10_UnsentChanges_AreSentAtTheStart()
      {
         using FolderHost host = new();
         host.Folders.Put(FolderHost.Vault, TestVault.Build("old"));
         await host.LeaveUnsentAsync(TestVault.Build("new"));
         AppServices.VaultSources = host.Vaults;

         AppBootstrapper.Start();

         UnsentReport report = await host.Vaults.StartReport!;
         _ = report.Left.Should().BeEmpty();
         _ = host.EditsIn().Should().Be("new");
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      private sealed class StubLeakFilter : ILocalLeakFilter
      {
         public bool IsDisposed { get; private set; }

         public string? Path => null;

         public DateTime BuiltUtc => DateTime.UnixEpoch;

         public ulong InsertedCount => 0;

         public bool MightContain(ReadOnlySpan<byte> ntlm) => false;

         public void Dispose() => IsDisposed = true;
      }
   }
}
