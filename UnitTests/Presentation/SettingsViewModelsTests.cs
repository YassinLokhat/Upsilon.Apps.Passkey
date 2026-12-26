using FluentAssertions;
using System.Runtime.CompilerServices;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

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
      [DataRow(false)]
      [DataRow(true)]
      /*
       * A new vault with no alert to notify is created after the warning, and
       * the session it opened ends with the dialog. When its settings are not
       * saved (here, the vault closed during the warning), the new vault never
       * stays open behind the login window either.
      */
      public async Task NewUser_WithoutAlertsToNotify_IsWarned_AndNeverLeftOpen(bool closedDuringWarning)
      {
         UnitTestsHelper.ClearTestEnvironment();
         string configured = Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory());
         FakeDialogService dialogs = new() { ConfirmAnswer = DialogResult.Yes };
         dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         if (closedDuringWarning)
         {
            dialogs.Warning = () => AppServices.Session.Database!.Close();
         }

         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Clipboard = new FakeClipboardService();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
         AppServices.Dialogs = dialogs;
         AppServices.Paths = new FakeAppPaths(Path.GetFullPath(Path.Join(UnitTestsHelper.ComputeTestDirectory(), "host-default")));
         AppServices.VaultSources = new PathVaultSourceFactory();
         FakeSettingsStore store = new();
         store.Current.DefaultDatabaseDirectory = configured;
         AppServices.Settings = store;

         string username = UnitTestsHelper.GetUsername();
         using (UserSettingsViewModel vm = new() { Username = username })
         {
            _clearAlertsToNotify(vm);
            vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
            await vm.SaveAsync();
         }

         dialogs.Warnings.Should().ContainSingle().Which.Should().Be(Strings.Msg_NoAlertsToNotify);
         dialogs.LastError.Should().BeNull();
         dialogs.Infos.Should().HaveCount(closedDuringWarning ? 0 : 1, "only a saved vault is announced");
         File.Exists(Path.Join(configured, AppServices.Cryptography.GetHash(username) + ".pku")).Should().BeTrue("creating writes the vault before its settings");
         AppServices.Session.Database.Should().BeNull("the new vault never stays open behind the login window");

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The settings close before the new vault is ready, with the app perhaps.
       * While the user is asked where to put it, nothing is created; while it is
       * created, it still gets the values chosen for it, then closes: auto-logout
       * would be off otherwise. Either way, no session opens behind the view that is
       * gone, and nothing is shown.
      */
      public async Task NewUser_SettingsClosedMeanwhile_OpensNoSession(bool duringThePrompt)
      {
         UnitTestsHelper.ClearTestEnvironment();
         ViewModelTestServices.InstallLogin(Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory()));
         RecordingLog log = new();
         AppServices.Log = log;
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;

         string username = UnitTestsHelper.GetUsername();
         using (UserSettingsViewModel vm = new() { Username = username, LogoutTimeout = 7, CleaningClipboardTimeout = 12 })
         {
            _clearAlertsToNotify(vm);
            if (duringThePrompt)
            {
               dialogs.Confirming = vm.OnClosed;
            }
            else
            {
               AppServices.VaultSources = new InterruptingVaultSourceFactory(vm.OnClosed);
            }

            vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
            await vm.SaveAsync();
         }

         dialogs.LastError.Should().BeNull();
         dialogs.Warnings.Should().BeEmpty();
         dialogs.Infos.Should().BeEmpty();
         log.Messages.Should().NotContain("INFO Session started.");
         AppServices.Session.Database.Should().BeNull();
         File.Exists(UnitTestsHelper.ComputeDatabaseFilePath()).Should().Be(!duringThePrompt);

         if (!duringThePrompt)
         {
            using LoginViewModel login = new();
            await login.SubmitUsernameAsync(username);
            (await login.SubmitPasskeyAsync(new FakeSecretInput { Value = "first passkey" })).Should().BeTrue("the new vault was closed");
            login.User!.Settings.LogoutTimeout.Should().Be(7);
            login.User.Settings.CleaningClipboardTimeout.Should().Be(12);
            login.Reset();
         }

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      [DataRow(true, false)]
      [DataRow(false, true)]
      [DataRow(true, true)]
      /*
       * During the first save of a new vault, the settings close, or that save fails
       * (here, the file was changed from outside, and putting the first values back
       * writes to it too). Its session ends either way. Once the settings closed, a
       * success is not announced any more: the vault would stay open meanwhile. A
       * failure always is.
      */
      public async Task NewUser_FirstSave_ShowsAFailure_ButNoSuccessOnceTheSettingsClosed(bool closed, bool fails)
      {
         UnitTestsHelper.ClearTestEnvironment();
         ViewModelTestServices.InstallLogin(Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory()));
         RecordingLog log = new();
         AppServices.Log = log;
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;

         string file = UnitTestsHelper.ComputeDatabaseFilePath();
         using UserSettingsViewModel vm = new() { Username = UnitTestsHelper.GetUsername() };
         _clearAlertsToNotify(vm);
         vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
         dialogs.Warning = () =>
         {
            if (fails)
            {
               File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-5));
            }

            if (closed)
            {
               vm.OnClosed();
            }
         };

         Func<Task> save = vm.SaveAsync;
         if (fails)
         {
            // Closing the vault cannot write to that file either, and says so.
            await save.Should().ThrowAsync<ExternalVaultReplacedException>();
         }
         else
         {
            await save();
         }

         dialogs.Warnings.Should().ContainSingle();
         dialogs.Infos.Should().BeEmpty();
         dialogs.LastError.Should().Be(fails
            ? Strings.Format(nameof(Strings.Msg_UserSaveFailed), Environment.NewLine, Strings.Msg_VaultReplacedExternally)
            : null);
         log.Messages.Any(m => m.StartsWith("ERROR User settings save failed: ", StringComparison.Ordinal)).Should().Be(fails);
         AppServices.Session.Database.Should().BeNull();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The settings of a new user close while the vault is being created, and its file
       * is then changed from outside: the values chosen cannot be saved, and closing the
       * vault fails too. It is closed all the same, and the user is still told.
      */
      public async Task NewUser_SettingsClosedMeanwhile_AFailedSaveIsStillShown()
      {
         UnitTestsHelper.ClearTestEnvironment();
         ViewModelTestServices.InstallLogin(Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory()));
         HookSerializationCenter serialization = new();
         AppServices.Serialization = serialization;
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;

         string username = UnitTestsHelper.GetUsername();
         using (UserSettingsViewModel vm = new() { Username = username })
         {
            AppServices.VaultSources = new InterruptingVaultSourceFactory(vm.OnClosed);
            vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });

            // The creation serializes no number: the first one is the first setting to save.
            _changeFileOnce(serialization, UnitTestsHelper.ComputeDatabaseFilePath(), static value => value is int);

            Func<Task> save = vm.SaveAsync;
            await save.Should().ThrowAsync<ExternalVaultReplacedException>("closing the vault writes to that file too");
         }

         dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_UserSaveFailed), Environment.NewLine, Strings.Msg_VaultReplacedExternally));
         dialogs.Infos.Should().BeEmpty();
         AppServices.Session.Database.Should().BeNull();

         using (LoginViewModel login = new())
         {
            await login.SubmitUsernameAsync(username);
            (await login.SubmitPasskeyAsync(new FakeSecretInput { Value = "first passkey" })).Should().BeTrue("the new vault was closed");
            login.Reset();
         }

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The settings close during the first save of a new vault, and the user opens
       * another vault before that save returns: the session of that other vault is
       * not the one to end.
      */
      public async Task NewUser_AnotherVaultOpenedDuringTheFirstSave_StaysOpen()
      {
         string otherUser = $"{UnitTestsHelper.GetUsername()}_other";
         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.ClearTestEnvironment(otherUser);
         ViewModelTestServices.InstallLogin(Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory()));
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         IDatabase other = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(), otherUser);

         using UserSettingsViewModel vm = new() { Username = UnitTestsHelper.GetUsername() };
         _clearAlertsToNotify(vm);
         vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
         dialogs.Warning = () =>
         {
            vm.OnClosed();

            // Once saved, the vault's look is applied: the last step before the session ends.
            theme.Applying = () =>
            {
               theme.Applying = null;
               AppServices.Session.StartSession(other);
            };
         };
         await vm.SaveAsync();

         AppServices.Session.Database.Should().BeSameAs(other);
         other.User.Should().NotBeNull();

         AppServices.Session.EndSession();
         UnitTestsHelper.ClearTestEnvironment(otherUser);
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * On a host without paths, the new vault goes to the user's folder, named after the
       * username: nothing is asked, and nothing stays in the app.
       */
      public async Task NewUser_OnAFolderHost_IsCreatedInTheFolder()
      {
         using FolderHost host = _installFolderHost();

         await _createUserAsync();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();

         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.LastError.Should().BeNull();
         dialogs.ConfirmCount.Should().Be(0);
         dialogs.Infos.Should().ContainSingle();
         host.Folders.NamesIn().Should().Equal(_vaultNameOf(nameof(SettingsViewModelsTests)));
         host.PrivateCopies.Should().BeEmpty();
         AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * The folder already has a file with that name, or does not answer, right away or once
       * the creation has started: the user is told, and no vault is created.
       */
      [DataRow("taken")]
      [DataRow("access lost")]
      [DataRow("access lost during the creation")]
      public async Task NewUser_OnAFolderHost_RefusedFolder_IsTold(string refusal)
      {
         using FolderHost host = _installFolderHost();
         string fileName = _vaultNameOf(nameof(SettingsViewModelsTests));
         switch (refusal)
         {
            case "taken":
               host.Folders.Put(fileName, [1]);
               break;
            case "access lost":
               host.Folders.Revoked = true;
               break;
            default:
               host.Folders.BeforeCall = call => host.Folders.Revoked = host.Folders.Calls[call - 1] == "GetDisplayName";
               break;
         }

         await _createUserAsync();

         ViewModelTestServices.Dialogs.LastError.Should().Be(refusal == "taken"
            ? Strings.Format(nameof(Strings.Msg_VaultTargetExists), fileName)
            : Strings.Format(nameof(Strings.Msg_VaultCreateFailed), Environment.NewLine, Strings.Error_FolderAccessLost));
         host.Folders.NamesIn().Should().HaveCount(refusal == "taken" ? 1 : 0);
         host.PrivateCopies.Should().BeEmpty();
         AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * Core cannot write the new vault, on a full device for instance: the user is told, and
       * nothing of it stays, in the folder or in the app.
       */
      public async Task NewUser_OnAFolderHost_RefusedByCore_LeavesNothing()
      {
         using FolderHost host = _installFolderHost();
         AppServices.Serialization = new HookSerializationCenter { Serializing = static _ => throw new IOException("full") };

         await _createUserAsync();

         ViewModelTestServices.Dialogs.LastError.Should()
            .Be(Strings.Format(nameof(Strings.Msg_VaultCreateFailed), Environment.NewLine, Strings.Error_FileAccess));
         host.Folders.NamesIn().Should().BeEmpty();
         host.PrivateCopies.Should().BeEmpty();
         AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * A folder can take seconds to answer: the settings closed meanwhile, and nothing is
       * created behind them.
       */
      public async Task NewUser_OnAFolderHost_SettingsClosedMeanwhile_CreatesNothing()
      {
         using FolderHost host = _installFolderHost();

         await _createUserAsync(vm => host.Folders.BeforeCall = _ => vm.OnClosed());

         host.Folders.Calls.Should().Equal("List");
         host.Folders.NamesIn().Should().BeEmpty();
         host.PrivateCopies.Should().BeEmpty();
         ViewModelTestServices.Dialogs.LastError.Should().BeNull();
      }

      /// <summary>A phone: no path to pick, vaults in the folder the user chose.</summary>
      private static FolderHost _installFolderHost()
      {
         ViewModelTestServices.InstallLogin(InMemoryVaultFolders.Folder);
         ViewModelTestServices.Dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         AppServices.Capabilities = HostCapabilities.Mobile;
         FolderHost host = new();
         AppServices.VaultSources = host.Vaults;
         return host;
      }

      private static async Task _createUserAsync(Action<UserSettingsViewModel>? opened = null)
      {
         using UserSettingsViewModel vm = new() { Username = nameof(SettingsViewModelsTests) };
         opened?.Invoke(vm);
         vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
         await vm.SaveAsync();
      }

      private static string _vaultNameOf(string username) => $"{UnitTestsHelper.CryptographyCenter.GetHash(username)}.pku";

      // The session of a vault that tells what it serializes, to act during a save.
      private static IDatabase _startSession(HookSerializationCenter serialization, [CallerMemberName] string username = "")
      {
         UnitTestsHelper.ClearTestEnvironment(username);
         ViewModelTestServices.Install();
         AppServices.Serialization = serialization;
         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            serialization,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(username),
            username,
            UnitTestsHelper.GetRandomStringArray());
         AppServices.Session.StartSession(database);
         return database;
      }

      // Changes the vault file from outside, as a sync client does, the first time such a
      // value is serialized.
      private static void _changeFileOnce(HookSerializationCenter serialization, string file, Func<object, bool> isTheMoment)
      {
         bool changed = false;
         serialization.Serializing = value =>
         {
            if (!changed && isTheMoment(value))
            {
               changed = true;
               File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-5));
            }
         };
      }

      private static void _clearAlertsToNotify(UserSettingsViewModel vm)
      {
         vm.NotifyActivityReview = vm.NotifyPasswordUpdateReminder = vm.NotifyDuplicatedPasswords = vm.NotifyPasswordLeaked = false;
         vm.NotifySecuritySettings = vm.NotifyInsufficientPasskeys = vm.NotifyWeakPasskey = vm.NotifyPasskeyLeaked = false;
         vm.NotifyWeakAccountPassword = vm.NotifyPasskeyReusedAsAccountPassword = false;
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
         store.Current.LoginIdleTimeoutSeconds.Should().Be(30);
         store.SaveCount.Should().Be(0);

         vm.Save();

         store.Current.LoginIdleTimeoutSeconds.Should().Be(0);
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

         AppServices.Lifecycle = new FakeLifecycle();
         new AppSettingsViewModel().SupportsBackgroundLock.Should().BeTrue();
      }

      [TestMethod]
      [DataRow(-1, 0)]
      [DataRow(300, 300)]
      [DataRow(301, 300)]
      public void AppSettings_BackgroundLock_StaysWithinItsBounds(int typed, int kept)
      {
         AppServices.Settings = new FakeSettingsStore();

         new AppSettingsViewModel { BackgroundLockSeconds = typed }.BackgroundLockSeconds.Should().Be(kept);
      }

      [TestMethod]
      public void ThemeOptions_UnknownCodeFallsBackToSystem()
      {
         ThemePreferences.Options.Select(o => o.Code).Should().Equal(ThemePreferences.SystemCode, ThemePreferences.LightCode, ThemePreferences.DarkCode);
         ThemePreferences.GetOptionOrDefault("nope").Code.Should().Be(ThemePreferences.SystemCode);
      }

      [TestMethod]
      public void AccentCode_IsKnownOnlyForAnAccent_ElseTheDefaultShows()
      {
         AccentPreferences.IsKnown(AccentPreferences.PinkCode).Should().BeTrue();
         AccentPreferences.IsKnown(" lime ").Should().BeTrue();
         AccentPreferences.IsKnown(string.Empty).Should().BeFalse("an empty vault accent color shows the default");
         AccentPreferences.IsKnown(null).Should().BeFalse();
         AccentPreferences.IsKnown("nope").Should().BeFalse("an unknown code is ignored, the default accent color shows");

         AccentPreferences.GetCodeOrDefault(string.Empty).Should().Be(AccentPreferences.DefaultCode);
      }

      [TestMethod]
      public async Task UserSettings_AccentIsPreviewed_RevertedWithoutSaving_AndSavedOnTheVault()
      {
         _ = _startSession(out IDatabase database);
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         using (UserSettingsViewModel vm = new())
         {
            vm.Accents.Select(a => a.Code).Should().Equal(AccentPreferences.Options.Select(o => o.Code), "there is no application accent color to follow");
            vm.SelectedAccent.Code.Should().Be(AccentPreferences.DefaultCode, "a new vault shows the default accent color");
            theme.Accents.Should().BeEmpty("opening the dialog previews nothing");

            vm.SelectedAccent = vm.Accents.First(a => a.Code == AccentPreferences.PinkCode);
            theme.Accents.Should().Equal(AccentPreferences.PinkCode);

            vm.EndPreview();
         }

         theme.Accents[^1].Should().Be(AccentPreferences.DefaultCode, "closed without saving, the saved accent color is painted again");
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
      public void UserSettings_OnClosed_EndsThePreview_ThenDisposes()
      {
         _ = _startSession(out IDatabase database);
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;
         using UserSettingsViewModel vm = new();
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;
         vm.SelectedAccent = vm.Accents.First(a => a.Code == AccentPreferences.PinkCode);

         vm.OnClosed();
         vm.OnClosed();

         theme.Accents.Should().Equal([AccentPreferences.PinkCode, AccentPreferences.DefaultCode], "closing reverts the unsaved preview, once");

         database.Close();
         closes.Should().Be(0, "a disposed editor no longer follows the session");
         vm.IsCloseRequested.Should().BeFalse();
      }

      [TestMethod]
      public async Task UserSettings_Save_KeepsAnEmptyAppearanceUntilAnotherIsPicked()
      {
         _ = _startSession(out IDatabase database);
         AppServices.Theme = new RecordingThemePlatform();
         ISettings settings = database.User!.Settings;
         settings.Language.Should().BeEmpty();
         settings.Theme.Should().BeEmpty();
         settings.Accent.Should().BeEmpty();

         using (UserSettingsViewModel vm = new())
         {
            vm.SelectedLanguage.Code.Should().Be(LocalizationService.SystemCode, "an empty vault language shows as Windows'");
            vm.SelectedTheme.Code.Should().Be(ThemePreferences.SystemCode, "an empty vault theme shows as Windows'");
            vm.SelectedAccent.Code.Should().Be(AccentPreferences.DefaultCode);
            await vm.SaveAsync();
            vm.EndPreview();
         }

         ((FakeDialogService)AppServices.Dialogs!).LastError.Should().BeNull();
         settings.Language.Should().BeEmpty("saving records no language change nobody made");
         settings.Theme.Should().BeEmpty();
         settings.Accent.Should().BeEmpty();

         using (UserSettingsViewModel vm = new())
         {
            vm.SelectedTheme = ThemePreferences.GetOptionOrDefault(ThemePreferences.DarkCode);
            await vm.SaveAsync();
            vm.EndPreview();
         }

         settings.Theme.Should().Be(ThemePreferences.DarkCode);

         using (UserSettingsViewModel vm = new())
         {
            vm.SelectedTheme = ThemePreferences.GetOptionOrDefault(ThemePreferences.SystemCode);
            await vm.SaveAsync();
            vm.EndPreview();
         }

         settings.Theme.Should().Be(ThemePreferences.SystemCode, "a picked value is stored as picked");
         settings.Language.Should().BeEmpty();
         settings.Accent.Should().BeEmpty();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The vault file is changed from outside, as soon as the first setting is applied
       * or just before the vault itself is written: the settings cannot be saved. The
       * user is told to reopen the vault, every previous value is back, and the settings
       * stay open. Putting the values back writes to that file too: that failure does
       * not hide the first one.
      */
      public async Task UserSettings_FailedSave_IsShown_AndPutsEveryValueBack(bool whenTheVaultIsWritten)
      {
         HookSerializationCenter serialization = new();
         IDatabase database = _startSession(serialization);
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         ISettings settings = database.User!.Settings;
         settings.LogoutTimeout = 3;
         settings.NumberOfMonthActivitiesToKeep = 6;
         settings.Theme = ThemePreferences.DarkCode;
         int alertsToNotify = settings.AlertsToNotify.Count;
         database.Save();

         using UserSettingsViewModel vm = new();
         vm.LogoutTimeout = 9;
         vm.NumberOfMonthActivitiesToKeep = 1;
         vm.SelectedTheme = ThemePreferences.GetOptionOrDefault(ThemePreferences.LightCode);
         vm.NotifyWeakPasskey = false;
         _changeFileOnce(serialization, database.DatabaseFile, value => whenTheVaultIsWritten ? value is IUser : value is int);
         await vm.SaveAsync();

         dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_UserSaveFailed), Environment.NewLine, Strings.Msg_VaultReplacedExternally));
         dialogs.Infos.Should().BeEmpty();
         vm.IsCloseRequested.Should().BeFalse();
         settings.LogoutTimeout.Should().Be(3);
         settings.NumberOfMonthActivitiesToKeep.Should().Be(6);
         settings.Theme.Should().Be(ThemePreferences.DarkCode);
         settings.AlertsToNotify.Count.Should().Be(alertsToNotify);

         Action end = () => AppServices.Session.EndSession();
         end.Should().Throw<ExternalVaultReplacedException>("the end of the session writes to that file too");

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The disk fails while the vault is written: the user is told why, the vault keeps
       * its previous values, which no undo turns back into the refused ones, and the
       * settings stay open with the picked ones. Saving again stores them.
      */
      public async Task UserSettings_FailedSave_CanBeTriedAgain()
      {
         HookSerializationCenter serialization = new();
         IDatabase database = _startSession(serialization);
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         ISettings settings = database.User!.Settings;

         using UserSettingsViewModel vm = new();
         vm.LogoutTimeout = 9;
         vm.SelectedTheme = ThemePreferences.GetOptionOrDefault(ThemePreferences.DarkCode);
         serialization.Serializing = static value =>
         {
            if (value is IUser)
            {
               throw new IOException("disk");
            }
         };
         await vm.SaveAsync();

         dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_UserSaveFailed), Environment.NewLine, Strings.Error_FileAccess));
         dialogs.Infos.Should().BeEmpty();
         vm.IsCloseRequested.Should().BeFalse();
         settings.LogoutTimeout.Should().Be(0);
         settings.Theme.Should().BeEmpty();
         database.EditHistory.CanUndo.Should().BeFalse();

         serialization.Serializing = null;
         await vm.SaveAsync();

         dialogs.Infos.Should().ContainSingle();
         vm.IsCloseRequested.Should().BeTrue();
         settings.LogoutTimeout.Should().Be(9);
         settings.Theme.Should().Be(ThemePreferences.DarkCode);

         AppServices.Session.EndSession();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The numeric settings stay within their bounds: a value above the bound
       * takes the bound, a negative one turns the feature off. When the bound
       * leaves the stored value as it was, the property is still raised so the
       * view shows the bound rather than what was typed. Saving stores the bounds.
      */
      public async Task UserSettings_NumericValues_StayWithinBoundsAndSave()
      {
         _ = _startSession(out IDatabase database);
         AppServices.Theme = new RecordingThemePlatform();

         using (UserSettingsViewModel vm = new())
         {
            (string Name, Action<int> Set, Func<int> Get, int Max)[] bounded =
            [
               (nameof(vm.LogoutTimeout), x => vm.LogoutTimeout = x, () => vm.LogoutTimeout, ISettings.MaxLogoutTimeout),
               (nameof(vm.CleaningClipboardTimeout), x => vm.CleaningClipboardTimeout = x, () => vm.CleaningClipboardTimeout, ISettings.MaxCleaningClipboardTimeout),
               (nameof(vm.ShowPasswordDelay), x => vm.ShowPasswordDelay = x, () => vm.ShowPasswordDelay, ISettings.MaxShowPasswordDelay),
               (nameof(vm.NumberOfOldPasswordToKeep), x => vm.NumberOfOldPasswordToKeep = x, () => vm.NumberOfOldPasswordToKeep, ISettings.MaxNumberOfOldPasswordToKeep),
               (nameof(vm.NumberOfMonthActivitiesToKeep), x => vm.NumberOfMonthActivitiesToKeep = x, () => vm.NumberOfMonthActivitiesToKeep, ISettings.MaxNumberOfMonthActivitiesToKeep),
            ];
            List<string?> changed = [];
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            foreach ((string name, Action<int> set, Func<int> get, int max) in bounded)
            {
               set(-1);
               get().Should().Be(0, name);

               set(max + 1);
               get().Should().Be(max, name);

               changed.Clear();
               set(int.MaxValue);
               get().Should().Be(max, name);
               changed.Should().Contain(name, "the view shows the bound, not what was typed");
            }

            await vm.SaveAsync();
            vm.EndPreview();
         }

         ((FakeDialogService)AppServices.Dialogs!).LastError.Should().BeNull();
         ISettings settings = database.User!.Settings;
         settings.LogoutTimeout.Should().Be(ISettings.MaxLogoutTimeout);
         settings.CleaningClipboardTimeout.Should().Be(ISettings.MaxCleaningClipboardTimeout);
         settings.ShowPasswordDelay.Should().Be(ISettings.MaxShowPasswordDelay);
         settings.NumberOfOldPasswordToKeep.Should().Be(ISettings.MaxNumberOfOldPasswordToKeep);
         settings.NumberOfMonthActivitiesToKeep.Should().Be(ISettings.MaxNumberOfMonthActivitiesToKeep);
      }

      [TestMethod]
      public void Session_PaintsTheVaultAppearance_ThenWindowsOnceItEnds()
      {
         _ = _startSession(out IDatabase database);
         RecordingThemePlatform theme = new();
         AppServices.Theme = theme;

         AppServices.Session.ApplySessionAppearance();
         theme.Accents[^1].Should().Be(AccentPreferences.DefaultCode, "a new vault shows the default accent color");
         theme.Themes[^1].Should().Be(ThemePreferences.SystemCode, "and Windows' theme");

         database.User!.Settings.Accent = AccentPreferences.LimeCode;
         database.User!.Settings.Theme = ThemePreferences.DarkCode;
         AppServices.Session.ApplySessionAppearance();
         theme.Accents[^1].Should().Be(AccentPreferences.LimeCode);
         theme.Themes[^1].Should().Be(ThemePreferences.DarkCode);

         int painted = theme.Themes.Count;
         AppServices.Session.EndSession();
         theme.Themes.Should().HaveCount(painted + 1, "theme and accent go back together, in one repaint");
         theme.Accents[^1].Should().Be(AccentPreferences.DefaultCode, "once the vault closes, the login screen's default accent color is back");
         theme.Themes[^1].Should().Be(ThemePreferences.SystemCode, "and Windows' theme");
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

         AccentPreferences.GetCodeOrDefault(" violet ").Should().Be(AccentPreferences.VioletCode);
         AccentPreferences.GetCodeOrDefault("nope").Should().Be(AccentPreferences.DefaultCode);
         AccentPreferences.GetCodeOrDefault(null).Should().Be(AccentPreferences.DefaultCode);
         AccentPreferences.GetOptionOrDefault("nope").Code.Should().Be(AccentPreferences.DefaultCode);
         AccentPreferences.Options.Should().OnlyContain(o => !string.IsNullOrWhiteSpace(o.DisplayName));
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
   }
}
