using FluentAssertions;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using UnitTests.Presentation.Fakes;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class JsonAppSettingsStoreTests
   {
      private string _directory = string.Empty;

      [TestInitialize]
      public void Initialize()
      {
         _directory = Path.Join(Path.GetTempPath(), $"passkey-settings-{Guid.NewGuid():N}");
         _ = Directory.CreateDirectory(_directory);
      }

      [TestCleanup]
      public void Cleanup()
      {
         AppServices.Reset();
         if (Directory.Exists(_directory))
         {
            Directory.Delete(_directory, recursive: true);
         }
      }

      [TestMethod]
      public void Load_MissingFile_WritesDefaultsAndReportsError()
      {
         FakeAppPaths paths = new(_directory);
         JsonAppSettingsStore store = new(paths);

         store.Load().Should().BeFalse();

         File.Exists(paths.ConfigFilePath).Should().BeTrue();
         store.Current.DefaultDatabaseDirectory.Should().Be(paths.DefaultDatabaseDirectory);
      }

      [TestMethod]
      public void Load_ConfigWithTheFormerAppearance_LoadsAndDropsItOnSave()
      {
         // config.json written by 2.0.0, which kept the language and theme there.
         FakeAppPaths paths = new(_directory);
         File.WriteAllText(paths.ConfigFilePath, """{ "Language": "fr", "Theme": "Dark", "LoginIdleTimeoutSeconds": 42 }""");
         JsonAppSettingsStore store = new(paths);

         store.Load().Should().BeTrue();
         store.Current.LoginIdleTimeoutSeconds.Should().Be(42);

         store.Save();
         string saved = File.ReadAllText(paths.ConfigFilePath);
         saved.Should().NotContain("\"Language\"").And.NotContain("\"Theme\"");
         saved.Should().Contain("\"LoginIdleTimeoutSeconds\": 42");
      }

      [TestMethod]
      public void Load_InvalidJson_FallsBackToDefaults()
      {
         RecordingLog log = new();
         AppServices.Log = log;
         FakeAppPaths paths = new(_directory);
         File.WriteAllText(paths.ConfigFilePath, "{ not json");
         JsonAppSettingsStore store = new(paths);

         store.Load().Should().BeFalse();

         store.Current.LoginIdleTimeoutSeconds.Should().Be(5);
         _ = log.Messages.Should().ContainSingle().Which
            .Should().Contain(nameof(System.Text.Json.JsonException)).And.NotContain("not json").And.NotContain(_directory);
      }

      [TestMethod]
      public void SaveThenLoad_RoundTripsPreferences()
      {
         string filterPath = Path.Join(_directory, "pwned-ntlm.pkbf");
         FakeAppPaths paths = new(_directory) { OfflineLeakFilterPath = filterPath };
         JsonAppSettingsStore store = new(paths);
         store.Current.LoginIdleTimeoutSeconds = 42;
         store.Current.LocalLeakDatabaseEnabled = true;
         store.Save();

         JsonAppSettingsStore reloaded = new(paths);
         reloaded.Load().Should().BeTrue();

         reloaded.Current.LoginIdleTimeoutSeconds.Should().Be(42);
         reloaded.Current.LocalLeakDatabaseEnabled.Should().BeTrue();
         reloaded.Current.LeakFilterConfig.FilterPath.Should().Be(filterPath);
      }

      [TestMethod]
      /*
       * The new settings go to a second file, which then takes the place of the first one. It
       * cannot be written here, a directory has its name: the settings in use are not touched.
       */
      public void Save_ThatFails_KeepsTheFormerFile()
      {
         FakeAppPaths paths = new(_directory);
         JsonAppSettingsStore store = new(paths);
         store.Current.LoginIdleTimeoutSeconds = 42;
         store.Save();
         _ = Directory.CreateDirectory($"{paths.ConfigFilePath}.tmp");

         store.Current.LoginIdleTimeoutSeconds = 43;
         Action save = store.Save;

         save.Should().Throw<Exception>().Where(static ex => ex is IOException || ex is UnauthorizedAccessException);
         JsonAppSettingsStore reloaded = new(paths);
         reloaded.Load().Should().BeTrue();
         reloaded.Current.LoginIdleTimeoutSeconds.Should().Be(42);
      }

      [TestMethod]
      /*
       * Another program holds the file for a moment as the app starts: this run goes on with
       * the defaults, and the settings of the user are not replaced by them.
       */
      public void Load_FileThatCannotBeReadNow_KeepsIt()
      {
         FakeAppPaths paths = new(_directory);
         JsonAppSettingsStore store = new(paths);
         store.Current.LoginIdleTimeoutSeconds = 42;
         store.Save();

         JsonAppSettingsStore unlucky = new(paths);
         using (new FileStream(paths.ConfigFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
         {
            unlucky.Load().Should().BeFalse();
         }

         unlucky.Current.LoginIdleTimeoutSeconds.Should().Be(5);
         JsonAppSettingsStore next = new(paths);
         next.Load().Should().BeTrue();
         next.Current.LoginIdleTimeoutSeconds.Should().Be(42);
      }

      [TestMethod]
      public void Load_HostWithoutOfflineFilter_DisablesIt()
      {
         FakeAppPaths paths = new(_directory);
         File.WriteAllText(paths.ConfigFilePath, """{ "LocalLeakDatabaseEnabled": true }""");
         JsonAppSettingsStore store = new(paths);

         store.Load().Should().BeTrue();

         store.Current.LocalLeakDatabaseEnabled.Should().BeFalse();
         store.Current.LeakFilterConfig.FilterPath.Should().BeEmpty();
      }

      [TestMethod]
      public void Load_KeepsCustomDatabaseDirectory()
      {
         FakeAppPaths paths = new(_directory);
         string custom = Path.Join(_directory, "custom");
         File.WriteAllText(paths.ConfigFilePath, $$"""{ "DefaultDatabaseDirectory": {{System.Text.Json.JsonSerializer.Serialize(custom)}} }""");
         JsonAppSettingsStore store = new(paths);

         store.Load().Should().BeTrue();

         store.Current.DefaultDatabaseDirectory.Should().Be(custom);
      }

      [TestMethod]
      public void HostCapabilities_PresetsDifferOnOfflineFilterAndClipboardHistory()
      {
         HostCapabilities.Desktop.SupportsOfflineLeakFilter.Should().BeTrue();
         HostCapabilities.Mobile.SupportsOfflineLeakFilter.Should().BeFalse();
         HostCapabilities.Desktop.SupportsClipboardHistoryScrub.Should().BeTrue();
         HostCapabilities.Mobile.SupportsClipboardHistoryScrub.Should().BeFalse();
         AppServices.Capabilities.Should().Be(HostCapabilities.Desktop);
      }
   }
}
