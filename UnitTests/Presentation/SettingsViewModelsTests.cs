using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class SettingsViewModelsTests
   {
      [TestCleanup]
      public void Cleanup()
      {
         AppServices.Session.EndSession();
         AppServices.Reset();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public async Task ExportThenImport_GoesThroughFileExchangeStreams()
      {
         FakeFileExchange files = _startSession(out IDatabase source);
         _ = source.User!.AddService("Exported service");
         source.User.Settings.LogoutTimeout = 5;
         source.User.Settings.CleaningClipboardTimeout = 10;
         source.User.Settings.ShowPasswordDelay = 500;
         source.Save();

         using (UserSettingsViewModel vm = new())
         {
            await vm.ExportAsync(json: true);
         }

         files.WriteRequests.Should().ContainSingle().Which.Should().Be(".json");
         string exported = files.Written!;
         exported.Should().Contain("Exported service");

         AppServices.Session.EndSession();
         UnitTestsHelper.ClearTestEnvironment();
         files = _startSession(out IDatabase target);
         files.ReadContent = exported;
         files.ReadExtension = ".JSON";

         using (UserSettingsViewModel vm = new())
         {
            await vm.ImportAsync();
         }

         ((FakeDialogService)AppServices.Dialogs!).LastError.Should().BeNull();
         target.User!.Services.Select(s => s.ServiceName).Should().Contain("Exported service");
         files.LastReadStream!.CanRead.Should().BeFalse("the picked stream is disposed after import");
      }

      [TestMethod]
      public async Task Export_DeclinedPlaintextWarning_NeverOpensADocument()
      {
         FakeFileExchange files = _startSession(out _);
         ((FakeDialogService)AppServices.Dialogs!).ConfirmAnswer = DialogResult.No;

         using UserSettingsViewModel vm = new();
         await vm.ExportAsync(json: false);

         files.WriteRequests.Should().BeEmpty();
      }

      [TestMethod]
      public async Task Import_UnsupportedExtension_IsRejectedWithoutReading()
      {
         FakeFileExchange files = _startSession(out IDatabase database);
         files.ReadContent = "[]";
         files.ReadExtension = ".txt";

         using UserSettingsViewModel vm = new();
         await vm.ImportAsync();

         database.User!.Services.Should().BeEmpty();
         ((FakeDialogService)AppServices.Dialogs!).LastError.Should().Contain(EnumDisplayHelper.FormatFieldValue(nameof(ImportExportError), nameof(ImportExportError.ExtensionFileNotSupported)));
      }

      [TestMethod]
      /*
       * A new vault defaults to the directory configured in the app settings,
       * where the next login by username looks for it, not the host's folder.
      */
      public async Task NewUser_IsCreatedInTheConfiguredDirectory()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string configured = Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory());
         string hostDefault = Path.GetFullPath(Path.Join(UnitTestsHelper.ComputeTestDirectory(), "host-default"));
         FakeDialogService dialogs = new() { ConfirmAnswer = DialogResult.Yes };
         dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Clipboard = new FakeClipboardService();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
         AppServices.Dialogs = dialogs;
         AppServices.Paths = new FakeAppPaths(hostDefault);
         AppServices.VaultSources = new PathVaultSourceFactory();
         FakeSettingsStore store = new();
         store.Current.DefaultDatabaseDirectory = configured;
         AppServices.Settings = store;

         string username = UnitTestsHelper.GetUsername();
         using (UserSettingsViewModel vm = new() { Username = username })
         {
            vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
            await vm.SaveAsync();
         }

         dialogs.LastError.Should().BeNull();
         string fileName = AppServices.Cryptography.GetHash(username) + ".pku";
         File.Exists(Path.Join(configured, fileName)).Should().BeTrue();
         File.Exists(Path.Join(hostDefault, fileName)).Should().BeFalse();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Document hosts (Android SAF) only write back what they checked out, so
       * the created document is checked out before Core writes the new vault.
      */
      public async Task NewUser_OnADocumentHost_IsCreatedInACheckedOutSource()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string root = Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory());
         FakeDialogService dialogs = new() { ConfirmAnswer = DialogResult.Yes };
         dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Clipboard = new FakeClipboardService();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
         AppServices.Dialogs = dialogs;
         AppServices.Capabilities = HostCapabilities.Mobile;
         AppServices.Paths = new FakeAppPaths(root);
         AppServices.Settings = new FakeSettingsStore();
         FakeDocumentSource document = new(Path.Join(root, "document", "vault.pku"));
         AppServices.VaultSources = new FakeDocumentSourceFactory(document);

         using (UserSettingsViewModel vm = new() { Username = UnitTestsHelper.GetUsername() })
         {
            vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
            await vm.SaveAsync();
         }

         dialogs.LastError.Should().BeNull();
         document.CheckedOutBeforeCreation.Should().BeTrue();
         File.Exists(document.WorkingPath).Should().BeTrue();

         UnitTestsHelper.ClearTestEnvironment();
      }

      private static FakeFileExchange _startSession(out IDatabase database)
      {
         UnitTestsHelper.ClearTestEnvironment();
         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Clipboard = new FakeClipboardService();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
         AppServices.Dialogs = new FakeDialogService { ConfirmAnswer = DialogResult.Yes };
         FakeFileExchange files = new();
         AppServices.Files = files;
         database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray());
         AppServices.Session.StartSession(database);
         return files;
      }

      [TestMethod]
      public void NormalizeUsername_TrimsAndHandlesNull()
      {
         CredentialRules.NormalizeUsername("  bob ").Should().Be("bob");
         CredentialRules.NormalizeUsername(null).Should().BeEmpty();
      }

      [TestMethod]
      public void PasskeyList_WithoutUser_StartsWithOneBlankRow_AndValidates()
      {
         using PasskeyListViewModel list = new(user: null);

         list.Entries.Should().ContainSingle();
         list.Entries[0].StoredIndex.Should().BeNull();
         list.ValidationError().Should().Be(Strings.Msg_NoPasswordEmpty);

         FakeSecretInput input = new();
         list.Entries[0].Attach(input);
         input.Value = "first";

         list.ValidationError().Should().BeEmpty();
         list.RevealAll().Should().Equal("first");
      }

      [TestMethod]
      public void PasskeyList_AddMoveRemove_KeepsIndexesAndAtLeastOneRow()
      {
         using PasskeyListViewModel list = new(user: null);
         PasskeyEntryViewModel first = list.Entries[0];
         PasskeyEntryViewModel? added = null;
         list.EntryAdded += (_, e) => added = e;

         PasskeyEntryViewModel second = list.Add();
         added.Should().BeSameAs(second);

         list.Move(second, -1).Should().BeTrue();
         list.Entries.Should().Equal(second, first);
         second.Index.Should().Be(0);
         first.Index.Should().Be(1);
         list.Move(second, -1).Should().BeFalse();

         second.DeleteCommand.Execute(null);
         list.Entries.Should().Equal(first);
         first.Index.Should().Be(0);

         list.Remove(first).Should().BeFalse();
         list.Entries.Should().ContainSingle();
      }

      [TestMethod]
      public void PasskeyEntry_Attach_MovesSeedIntoControl_AndClearWipesIt()
      {
         using PasskeyEntryViewModel entry = new(AppServices.SecretProtector.Protect("stored"), storedIndex: 0);
         entry.Reveal().Should().Be("stored");

         FakeSecretInput input = new();
         entry.Attach(input);
         input.Value.Should().Be("stored");

         input.Value = "edited";
         entry.Reveal().Should().Be("edited");

         entry.Dispose();
         input.Value.Should().BeEmpty();
      }

      [TestMethod]
      public void PasskeyEntry_ReattachToNewControl_MovesTypedSecretAndWipesOldOne()
      {
         using PasskeyEntryViewModel entry = new(seed: null, storedIndex: null);
         FakeSecretInput first = new();
         FakeSecretInput second = new();
         entry.Attach(first);
         first.Value = "typed";

         entry.Attach(second);

         second.Value.Should().Be("typed");
         first.Value.Should().BeEmpty();
         entry.Reveal().Should().Be("typed");
      }

      [TestMethod]
      public void AppSettings_EditsApplyOnlyOnSave()
      {
         FakeSettingsStore store = new();
         AppServices.Settings = store;
         store.Current.LoginIdleTimeoutSeconds = 30;

         AppSettingsViewModel vm = new();
         vm.LoginIdleTimeoutSeconds.Should().Be(30);

         vm.LoginIdleTimeoutSeconds = 0;
         vm.SelectedTheme = ThemePreferences.GetOptionOrDefault(ThemePreferences.DarkCode);
         store.Current.LoginIdleTimeoutSeconds.Should().Be(30);
         store.SaveCount.Should().Be(0);

         _ = vm.Save();

         store.Current.LoginIdleTimeoutSeconds.Should().Be(0);
         store.Current.Theme.Should().Be(ThemePreferences.DarkCode);
         store.SaveCount.Should().Be(1);
      }

      [TestMethod]
      public void AppSettings_NegativeValuesClampToZero_AndResetRestoresDefaults()
      {
         FakeSettingsStore store = new();
         AppServices.Settings = store;

         AppSettingsViewModel vm = new()
         {
            LoginIdleTimeoutSeconds = -5,
            OfflineLeakFilterAutoUpdateFrequency = -1,
         };

         vm.LoginIdleTimeoutSeconds.Should().Be(0);
         vm.OfflineLeakFilterAutoUpdateFrequency.Should().Be(0);

         vm.Reset();

         vm.LoginIdleTimeoutSeconds.Should().Be(new AppSettings().LoginIdleTimeoutSeconds);
         store.SaveCount.Should().Be(1);
      }

      [TestMethod]
      public void AppSettings_BackgroundLock_IsOfferedOnlyToHostsReportingBackgrounds()
      {
         AppServices.Settings = new FakeSettingsStore();

         new AppSettingsViewModel().SupportsBackgroundLock.Should().BeFalse();

         AppServices.Lifecycle = new SilentLifecycle();
         new AppSettingsViewModel().SupportsBackgroundLock.Should().BeTrue();
      }

      [TestMethod]
      public void ThemeOptions_UnknownCodeFallsBackToSystem()
      {
         ThemePreferences.Options.Select(o => o.Code).Should().Equal(ThemePreferences.SystemCode, ThemePreferences.LightCode, ThemePreferences.DarkCode);
         ThemePreferences.GetOptionOrDefault("nope").Code.Should().Be(ThemePreferences.SystemCode);
      }

      [TestMethod]
      public void ThemeOverride_IsAKnownThemeOnly()
      {
         ThemePreferences.IsOverride(ThemePreferences.LightCode).Should().BeTrue();
         ThemePreferences.IsOverride(" system ").Should().BeTrue();
         ThemePreferences.IsOverride(string.Empty).Should().BeFalse("empty follows the application theme");
         ThemePreferences.IsOverride(null).Should().BeFalse();
         ThemePreferences.IsOverride("nope").Should().BeFalse("an unknown code is ignored, the application theme applies");
      }

      [TestMethod]
      public void AppSettings_SaysWhenTheOpenVaultKeepsItsOwnTheme()
      {
         _ = _startSession(out IDatabase database);
         AppServices.Settings = new FakeSettingsStore();
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         AppSettingsViewModel followingVault = new();
         followingVault.VaultUsesOwnTheme.Should().BeFalse("a new vault follows the application theme");
         followingVault.VaultThemeNote.Should().BeEmpty();

         database.User!.Settings.Theme = ThemePreferences.LightCode;

         AppSettingsViewModel vm = new();
         vm.VaultUsesOwnTheme.Should().BeTrue();
         vm.VaultThemeNote.Should().Contain(Strings.Label_UseAppTheme);

         vm.SelectedTheme = ThemePreferences.GetOptionOrDefault(ThemePreferences.DarkCode);
         theme.Themes.Should().ContainSingle().Which.Should().Be(ThemePreferences.LightCode, "the vault's own theme still wins while it is open");

         AppServices.Session.EndSession();
         new AppSettingsViewModel().VaultUsesOwnTheme.Should().BeFalse("no vault is open any more");
      }

      [TestMethod]
      public void AccentOverride_IsAKnownAccentOnly_AndWinsOverTheApplications()
      {
         AccentPreferences.IsOverride(AccentPreferences.PinkCode).Should().BeTrue();
         AccentPreferences.IsOverride(" lime ").Should().BeTrue();
         AccentPreferences.IsOverride(string.Empty).Should().BeFalse("empty follows the application accent color");
         AccentPreferences.IsOverride(null).Should().BeFalse();
         AccentPreferences.IsOverride("nope").Should().BeFalse("an unknown code is ignored, the application accent applies");

         AccentPreferences.ResolveEffective(AccentPreferences.SkyCode, AccentPreferences.PinkCode).Should().Be(AccentPreferences.PinkCode);
         AccentPreferences.ResolveEffective(AccentPreferences.SkyCode, string.Empty).Should().Be(AccentPreferences.SkyCode);
         AccentPreferences.ResolveEffective("nope", "nope").Should().Be(AccentPreferences.DefaultCode);
      }

      [TestMethod]
      public void AppSettings_SaysWhenTheOpenVaultKeepsItsOwnAccent()
      {
         _ = _startSession(out IDatabase database);
         AppServices.Settings = new FakeSettingsStore();
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         AppSettingsViewModel followingVault = new();
         followingVault.VaultUsesOwnAccent.Should().BeFalse("a new vault follows the application accent color");
         followingVault.VaultAccentNote.Should().BeEmpty();

         database.User!.Settings.Accent = AccentPreferences.PinkCode;

         AppSettingsViewModel vm = new();
         vm.VaultUsesOwnAccent.Should().BeTrue();
         vm.VaultAccentNote.Should().Contain(Strings.Label_UseAppAccent);
         vm.VaultUsesOwnTheme.Should().BeFalse("only the accent color is the vault's own");

         vm.SelectedAccent = AccentPreferences.GetOptionOrDefault(AccentPreferences.BlueCode);
         theme.Accents.Should().ContainSingle().Which.Should().Be(AccentPreferences.PinkCode, "the vault's own accent color still wins while it is open");

         vm.EndPreview(saved: false);
         theme.Accents[^1].Should().Be(AccentPreferences.PinkCode);
      }

      [TestMethod]
      public async Task UserSettings_AccentIsPreviewed_RevertedWithoutSaving_AndSavedOnTheVault()
      {
         _ = _startSession(out IDatabase database);
         FakeSettingsStore store = new();
         store.Current.Accent = AccentPreferences.SkyCode;
         AppServices.Settings = store;
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         using (UserSettingsViewModel vm = new())
         {
            vm.Accents[0].Code.Should().BeEmpty("the application's accent color comes first");
            vm.Accents.Skip(1).Select(a => a.Code).Should().Equal(AccentPreferences.Options.Select(o => o.Code));
            vm.SelectedAccent.Should().BeSameAs(vm.Accents[0], "a new vault follows the application accent color");
            theme.Accents.Should().BeEmpty("opening the dialog previews nothing");

            vm.SelectedAccent = vm.Accents.First(a => a.Code == AccentPreferences.PinkCode);
            theme.Accents.Should().Equal(AccentPreferences.PinkCode);

            vm.SelectedAccent = vm.Accents[0];
            theme.Accents[^1].Should().Be(AccentPreferences.SkyCode, "following the application shows its accent color");

            vm.SelectedAccent = vm.Accents.First(a => a.Code == AccentPreferences.PinkCode);
            vm.EndPreview();
         }

         theme.Accents[^1].Should().Be(AccentPreferences.SkyCode, "closed without saving, the saved accent color is painted again");
         database.User!.Settings.Accent.Should().BeEmpty();

         using (UserSettingsViewModel vm = new())
         {
            vm.SelectedAccent = vm.Accents.First(a => a.Code == AccentPreferences.VioletCode);
            await vm.SaveAsync();
            vm.EndPreview();
         }

         ((FakeDialogService)AppServices.Dialogs!).LastError.Should().BeNull();
         database.User!.Settings.Accent.Should().Be(AccentPreferences.VioletCode);
         theme.Accents[^1].Should().Be(AccentPreferences.VioletCode, "a saved accent color stays painted");

         using UserSettingsViewModel reopened = new();
         reopened.SelectedAccent.Code.Should().Be(AccentPreferences.VioletCode);
      }

      [TestMethod]
      public void Session_PaintsTheVaultAccent_ThenTheApplicationsOnceItEnds()
      {
         _ = _startSession(out IDatabase database);
         FakeSettingsStore store = new();
         store.Current.Accent = AccentPreferences.SkyCode;
         AppServices.Settings = store;
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         AppServices.Session.ApplySessionTheme();
         theme.Accents[^1].Should().Be(AccentPreferences.SkyCode, "a new vault follows the application accent color");

         database.User!.Settings.Accent = AccentPreferences.LimeCode;
         AppServices.Session.ApplySessionTheme();
         theme.Accents[^1].Should().Be(AccentPreferences.LimeCode);

         AppServices.Session.EndSession();
         theme.Accents[^1].Should().Be(AccentPreferences.SkyCode, "once the vault closes, the application accent color is back");
      }

      [TestMethod]
      public void AccentOptions_StartWithTheMintDefault_AndUnknownCodesFallBackToIt()
      {
         AccentPreferences.Options.Select(o => o.Code).Should().Equal(
            AccentPreferences.MintCode,
            AccentPreferences.SkyCode,
            AccentPreferences.BlueCode,
            AccentPreferences.VioletCode,
            AccentPreferences.PinkCode,
            AccentPreferences.LimeCode);
         AccentPreferences.DefaultCode.Should().Be(AccentPreferences.MintCode);
         new AppSettings().Accent.Should().Be(AccentPreferences.DefaultCode);

         AccentPreferences.GetCodeOrDefault(" violet ").Should().Be(AccentPreferences.VioletCode);
         AccentPreferences.GetCodeOrDefault("nope").Should().Be(AccentPreferences.DefaultCode);
         AccentPreferences.GetCodeOrDefault(null).Should().Be(AccentPreferences.DefaultCode);
         AccentPreferences.GetOptionOrDefault("nope").Code.Should().Be(AccentPreferences.DefaultCode);
         AccentPreferences.Options.Should().OnlyContain(o => !string.IsNullOrWhiteSpace(o.DisplayName));
      }

      [TestMethod]
      public void AppSettings_AccentIsPreviewedAtOnce_AndRevertedWhenClosedWithoutSaving()
      {
         FakeSettingsStore store = new();
         AppServices.Settings = store;
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         AppSettingsViewModel vm = new();
         vm.SelectedAccent.Code.Should().Be(AccentPreferences.DefaultCode);
         theme.Accents.Should().BeEmpty("opening the dialog previews nothing");

         vm.SelectedAccent = AccentPreferences.GetOptionOrDefault(AccentPreferences.VioletCode);
         theme.Accents.Should().Equal(AccentPreferences.VioletCode);
         store.Current.Accent.Should().Be(AccentPreferences.DefaultCode);

         vm.EndPreview(saved: false);

         theme.Accents.Should().Equal(AccentPreferences.VioletCode, AccentPreferences.DefaultCode);
         store.Current.Accent.Should().Be(AccentPreferences.DefaultCode);
         store.SaveCount.Should().Be(0);
      }

      [TestMethod]
      public void AppSettings_AccentIsSaved_AndResetToTheDefault()
      {
         FakeSettingsStore store = new();
         AppServices.Settings = store;
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         AppSettingsViewModel vm = new()
         {
            SelectedAccent = AccentPreferences.GetOptionOrDefault(AccentPreferences.PinkCode),
         };
         _ = vm.Save();
         vm.EndPreview(saved: true);

         store.Current.Accent.Should().Be(AccentPreferences.PinkCode);
         theme.Accents[^1].Should().Be(AccentPreferences.PinkCode);

         AppSettingsViewModel reopened = new();
         reopened.SelectedAccent.Code.Should().Be(AccentPreferences.PinkCode);

         reopened.Reset();

         store.Current.Accent.Should().Be(AccentPreferences.DefaultCode);
         reopened.SelectedAccent.Code.Should().Be(AccentPreferences.DefaultCode);
         theme.Accents[^1].Should().Be(AccentPreferences.DefaultCode);
      }

      private sealed class RecordingThemePlatform : IThemePlatform
      {
         public List<string> Themes { get; } = [];

         public List<string> Accents { get; } = [];

         public event EventHandler? SystemThemeChanged { add { } remove { } }

         public void Apply(string themePreference) => Themes.Add(themePreference);

         public void ApplyAccent(string accent) => Accents.Add(accent);
      }

      private sealed class SilentLifecycle : IAppLifecycle
      {
         public event EventHandler? EnteredBackground { add { } remove { } }

         public event EventHandler? Resumed { add { } remove { } }
      }

      private sealed class FakeSecretInput : ISecretInput
      {
         public string Value { get; set; } = string.Empty;

         public string Read() => Value;

         public void Write(string secret) => Value = secret;

         public void Clear() => Value = string.Empty;
      }

      private sealed class FakeFileExchange : IFileExchange
      {
         public string ReadContent { get; set; } = string.Empty;

         public string ReadExtension { get; set; } = ".json";

         public MemoryStream? LastReadStream { get; private set; }

         public List<string> WriteRequests { get; } = [];

         public string? Written { get; private set; }

         public Task<ExchangeFile?> OpenReadAsync(string title, IReadOnlyList<string> extensions, CancellationToken cancellationToken = default)
         {
            LastReadStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ReadContent));
            return Task.FromResult<ExchangeFile?>(new ExchangeFile(LastReadStream, ReadExtension, "picked" + ReadExtension));
         }

         public Task<ExchangeFile?> OpenWriteAsync(string title, string suggestedFileName, string extension, CancellationToken cancellationToken = default)
         {
            WriteRequests.Add(extension);
            CapturingStream stream = new(text => Written = text);
            return Task.FromResult<ExchangeFile?>(new ExchangeFile(stream, extension, suggestedFileName));
         }

         private sealed class CapturingStream(Action<string> onDispose) : MemoryStream
         {
            protected override void Dispose(bool disposing)
            {
               if (disposing)
               {
                  onDispose(System.Text.Encoding.UTF8.GetString(ToArray()));
               }

               base.Dispose(disposing);
            }
         }
      }

      private sealed class FakeSettingsStore : IAppSettingsStore
      {
         public AppSettings Current { get; set; } = CreateDefaultSettings();

         public string ConfigFilePath => "config.json";

         public int SaveCount { get; private set; }

         public bool Load() => true;

         public void Save() => SaveCount++;

         public AppSettings CreateDefault() => CreateDefaultSettings();

         private static AppSettings CreateDefaultSettings() => new() { DefaultDatabaseDirectory = Path.GetTempPath() };
      }

      private sealed class FakeDocumentSourceFactory(FakeDocumentSource document) : IVaultSourceFactory
      {
         public Task<IVaultSource> OpenPathAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

         public Task<IVaultSource> CreatePathAsync(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

         public Task<IVaultSource?> CreateInteractiveAsync(string suggestedFileName, CancellationToken cancellationToken = default)
            => Task.FromResult<IVaultSource?>(document);
      }

      /// <summary>Like the SAF source, the private working directory only exists once checked out.</summary>
      private sealed class FakeDocumentSource(string workingPath) : IVaultSource
      {
         public string WorkingPath { get; } = workingPath;

         public string DisplayName => "vault.pku";

         public string Location => "content://document";

         public bool CheckedOutBeforeCreation { get; private set; }

         public Task<VaultCheckoutResult> CheckoutAsync(CancellationToken cancellationToken = default)
         {
            CheckedOutBeforeCreation = !File.Exists(WorkingPath);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(WorkingPath)!);
            return Task.FromResult(VaultCheckoutResult.Fresh);
         }

         public Task<VaultWriteBackResult> WriteBackAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(CheckedOutBeforeCreation ? VaultWriteBackResult.Written : VaultWriteBackResult.Failed);

         public Task<bool> DeleteAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

         public Task<bool> RenameAsync(string newFileName, CancellationToken cancellationToken = default) => Task.FromResult(false);

         public ValueTask DisposeAsync() => ValueTask.CompletedTask;
      }
   }
}
