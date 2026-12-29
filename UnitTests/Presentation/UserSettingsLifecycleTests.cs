using System.Text.Json.Nodes;
using FluentAssertions;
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
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace UnitTests.Presentation
{
   /// <summary>
   /// User settings on an open vault: plain save, credential change with rename,
   /// delete, and import / export through real files (<see cref="PathFileExchange"/>).
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class UserSettingsLifecycleTests
   {
      private const string TestUsername = nameof(UserSettingsLifecycleTests);
      private const string RenamedUsername = TestUsername + "Renamed";

      private IDatabase? _database;
      private string _exchangeDirectory = string.Empty;

      private static FakeDialogService _dialogs => ViewModelTestServices.Dialogs;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
         AppServices.VaultSources = new PathVaultSourceFactory();
         AppServices.Files = new PathFileExchange(ViewModelTestServices.Dialogs);

         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         UnitTestsHelper.ClearTestEnvironment(RenamedUsername);
         _exchangeDirectory = Path.GetFullPath(Path.Join(UnitTestsHelper.ComputeTestDirectory(TestUsername), "exchange"));
         _database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TestUsername);
         _ = Directory.CreateDirectory(_exchangeDirectory);
         AppServices.Session.TrackVaultSource(_database, new PathVaultSource(_database.DatabaseFile));
         AppServices.Session.StartSession(_database);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _database = null;
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         UnitTestsHelper.ClearTestEnvironment(RenamedUsername);
      }

      [TestMethod]
      /*
       * The editor loads the vault settings; the "enabled" switches map to
       * default values, and every notify switch feeds the alert list.
      */
      public async Task Case01_Editor_LoadsSettingsAndBuildsAlertList()
      {
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         _ = vm.IsNewUser.Should().BeFalse();
         _ = vm.Username.Should().Be(TestUsername);
         _ = vm.Title.Should().NotBeNullOrEmpty();

         vm.LogoutTimeoutChecked = false;
         _ = vm.LogoutTimeout.Should().Be(0);
         vm.LogoutTimeoutChecked = true;
         _ = vm.LogoutTimeout.Should().Be(5);
         vm.CleaningClipboardTimeoutChecked = false;
         vm.CleaningClipboardTimeoutChecked = true;
         _ = vm.CleaningClipboardTimeout.Should().Be(30);
         vm.ShowPasswordDelayChecked = false;
         vm.ShowPasswordDelayChecked = true;
         _ = vm.ShowPasswordDelay.Should().Be(500);
         vm.NumberOfOldPasswordToKeepChecked = false;
         _ = vm.NumberOfOldPasswordToKeep.Should().Be(0);
         vm.NumberOfOldPasswordToKeepChecked = true;
         _ = vm.NumberOfOldPasswordToKeep.Should().Be(10);
         vm.NumberOfMonthActivitiesToKeepChecked = false;
         _ = vm.NumberOfMonthActivitiesToKeep.Should().Be(0);
         vm.NumberOfMonthActivitiesToKeepChecked = true;
         _ = vm.NumberOfMonthActivitiesToKeep.Should().Be(12);
         vm.LogoutTimeoutChecked = true;
         vm.NumberOfMonthActivitiesToKeepChecked = true;

         vm.NotifyActivityReview = vm.NotifyPasswordUpdateReminder = vm.NotifyDuplicatedPasswords = vm.NotifyPasswordLeaked = true;
         vm.NotifySecuritySettings = vm.NotifyInsufficientPasskeys = vm.NotifyWeakPasskey = vm.NotifyPasskeyLeaked = true;
         vm.NotifyWeakAccountPassword = vm.NotifyPasskeyReusedAsAccountPassword = true;
         _ = vm.BuildAlertsToNotify().Count.Should().Be(11);

         vm.NotifyActivityReview = vm.NotifyPasswordUpdateReminder = vm.NotifyDuplicatedPasswords = vm.NotifyPasswordLeaked = false;
         vm.NotifySecuritySettings = vm.NotifyInsufficientPasskeys = vm.NotifyWeakPasskey = vm.NotifyPasskeyLeaked = false;
         vm.NotifyWeakAccountPassword = vm.NotifyPasskeyReusedAsAccountPassword = false;
         _ = vm.BuildAlertsToNotify().Count.Should().Be(0);

         vm.SelectedLanguage = vm.Languages[^1];
         vm.SelectedTheme = vm.Themes[^1];
         vm.OnLanguageChanged();
         _ = vm.SelectedLanguage.Code.Should().Be(vm.Languages[^1].Code);
         _ = vm.SelectedTheme.Code.Should().Be(vm.Themes[^1].Code);
         vm.OnThemeChanged();

         await ((AsyncRelayCommand)vm.ViewActivitiesCommand).ExecuteAsync(null);
         _ = _dialogs.ShownRequests.OfType<ActivitiesRequest>().Single().SearchCriteria.Should().Be(_database!.User!.ItemId);

         vm.Dispose();
         vm.Dispose();
      }

      [TestMethod]
      /*
       * A plain save writes the settings, warns when no alert is selected and
       * closes the editor; an empty username is refused.
      */
      public async Task Case02_PlainSave_WritesSettingsAndCloses()
      {
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         int closed = 0;
         vm.CloseRequested += (_, _) => closed++;

         vm.Username = "   ";
         await vm.SaveAsync();
         _ = _dialogs.LastError.Should().Be(Strings.Msg_UsernameEmpty);
         _ = closed.Should().Be(0);

         vm.Username = TestUsername;
         vm.LogoutTimeout = 7;
         vm.NotifyActivityReview = vm.NotifyPasswordUpdateReminder = vm.NotifyDuplicatedPasswords = vm.NotifyPasswordLeaked = false;
         vm.NotifySecuritySettings = vm.NotifyInsufficientPasskeys = vm.NotifyWeakPasskey = vm.NotifyPasskeyLeaked = false;
         vm.NotifyWeakAccountPassword = vm.NotifyPasskeyReusedAsAccountPassword = false;
         await ((AsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null);

         _ = _dialogs.Warnings.Should().ContainSingle().Which.Should().Be(Strings.Msg_NoAlertsToNotify);
         _ = _dialogs.Infos.Should().ContainSingle();
         _ = closed.Should().Be(1);
         _ = _database!.User!.Settings.LogoutTimeout.Should().Be(7);
         _ = _database.User.Settings.AlertsToNotify.Count.Should().Be(0);
         _ = AppServices.Session.Database.Should().BeSameAs(_database, "a plain save keeps the session");

         // A host that has not closed the view yet: saving again does nothing.
         await vm.SaveAsync();
         _ = closed.Should().Be(1);
         _ = vm.IsCloseRequested.Should().BeTrue();
         _ = _dialogs.Infos.Should().ContainSingle("a closing editor saves nothing more");
      }

      [TestMethod]
      /*
       * Changing the username needs the old then the new credentials; declining
       * changes nothing, confirming saves, ends the session and renames the file.
      */
      public async Task Case03_UsernameChange_ConfirmsThenRenamesTheVault()
      {
         string oldFile = Path.GetFullPath(_database!.DatabaseFile);
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess()) { Username = RenamedUsername };

         await vm.SaveAsync();
         _ = _database.User!.Username.Should().Be(TestUsername, "the stored credentials were not confirmed");
         _ = AppServices.Session.Database.Should().NotBeNull();

         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         int closed = 0;
         vm.CloseRequested += (_, _) => closed++;
         await vm.SaveAsync();

         _ = closed.Should().Be(1);
         _ = AppServices.Session.Database.Should().BeNull();
         string renamed = Path.Join(Path.GetDirectoryName(oldFile), AppServices.Cryptography.GetHash(RenamedUsername) + ".pku");
         _ = SpinWait.SpinUntil(() => File.Exists(renamed), TimeSpan.FromSeconds(10)).Should().BeTrue();
         _ = File.Exists(oldFile).Should().BeFalse();
         _ = _dialogs.ShownRequests.OfType<ConfirmCredentialsRequest>().Select(r => r.IsNew).Should().Equal(false, false, true);
      }

      [TestMethod]
      /*
       * A rename onto an existing vault file is refused before anything is saved.
      */
      public async Task Case04_UsernameChange_RefusesAnExistingTarget()
      {
         string target = Path.Join(Path.GetDirectoryName(Path.GetFullPath(_database!.DatabaseFile)), AppServices.Cryptography.GetHash(RenamedUsername) + ".pku");
         File.WriteAllText(target, "occupied");
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;

         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess()) { Username = RenamedUsername };
         await vm.SaveAsync();

         _ = _dialogs.LastError.Should().Contain(Path.GetFileName(target));
         _ = _database.User!.Username.Should().Be(TestUsername);
         _ = AppServices.Session.Database.Should().BeSameAs(_database);
      }

      [TestMethod]
      /*
       * Deleting asks twice and re-checks the credentials; any refusal keeps
       * the vault, the full confirmation deletes it and ends the session.
      */
      public async Task Case05_Delete_AsksTwiceThenDeletes()
      {
         string file = Path.GetFullPath(_database!.DatabaseFile);
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());

         _dialogs.ConfirmAnswer = DialogResult.No;
         await ((AsyncRelayCommand)vm.DeleteCommand).ExecuteAsync(null);
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         await vm.DeleteAsync();
         _ = File.Exists(file).Should().BeTrue("the credentials were not confirmed");

         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         int closed = 0;
         vm.CloseRequested += (_, _) => closed++;
         await vm.DeleteAsync();

         _ = closed.Should().Be(1);
         _ = _dialogs.Infos.Should().ContainSingle().Which.Should().Contain(TestUsername);
         _ = AppServices.Session.Database.Should().BeNull();
         _ = SpinWait.SpinUntil(() => !File.Exists(file), TimeSpan.FromSeconds(10)).Should().BeTrue();

         // Nothing left to delete, import or export.
         await vm.DeleteAsync();
         await vm.ImportAsync();
         await vm.ExportAsync(json: true);
         _ = _dialogs.Infos.Should().ContainSingle();
      }

      [TestMethod]
      /*
       * Export then import through real files: unsaved changes are saved first
       * (or the action is dropped), a cancelled pick does nothing, and an import
       * of an unrelated file reports the reason.
      */
      public async Task Case06_ExportImport_GoThroughPickedFiles()
      {
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         _ = _database!.User!.AddService("Exported service");

         // Unsaved change, declined save: nothing is exported.
         _dialogs.ConfirmAnswer = DialogResult.Cancel;
         await ((AsyncRelayCommand)vm.ExportJsonCommand).ExecuteAsync(null);
         _ = _dialogs.ConfirmCount.Should().Be(1);

         // Saved first, then the plaintext warning, then a cancelled pick.
         _dialogs.ConfirmAnswer = DialogResult.OK;
         await vm.ExportAsync(json: true);
         _ = _database.User.HasChanged().Should().BeFalse();

         _dialogs.ConfirmAnswer = DialogResult.Yes;
         string json = Path.Join(_exchangeDirectory, "export.json");
         _dialogs.SaveFileAnswer = json;
         await vm.ExportAsync(json: true);
         _ = File.ReadAllText(json).Should().Contain("Exported service");

         string csv = Path.Join(_exchangeDirectory, "export.csv");
         _dialogs.SaveFileAnswer = csv;
         await ((AsyncRelayCommand)vm.ExportCsvCommand).ExecuteAsync(null);
         _ = File.Exists(csv).Should().BeTrue();
         _ = _dialogs.Infos.Should().HaveCount(2);

         // Import: cancelled pick, then a file that is not a vault export.
         await ((AsyncRelayCommand)vm.ImportCommand).ExecuteAsync(null);
         string junk = Path.Join(_exchangeDirectory, "junk.json");
         File.WriteAllText(junk, "not json at all");
         _dialogs.OpenFileAnswer = junk;
         await vm.ImportAsync();
         _ = _dialogs.LastError.Should().StartWith(Strings.Msg_ImportFailed);

         // Re-importing our own export is refused because the service exists.
         _dialogs.OpenFileAnswer = json;
         await vm.ImportAsync();
         _ = _dialogs.LastError.Should().StartWith(Strings.Msg_ImportFailed);
      }

      [TestMethod]
      /*
       * The file exchange maps extensions to dialog filters, refuses unknown
       * ones and returns null on a cancelled pick.
      */
      public async Task Case07_PathFileExchange_OpensPickedFiles()
      {
         PathFileExchange files = new(_dialogs);
         Action noDialogs = () => _ = new PathFileExchange(null!);
         _ = noDialogs.Should().Throw<ArgumentNullException>();

         _ = (await files.OpenReadAsync("t", [".json", ".csv", ".pku"])).Should().BeNull();
         _ = (await files.OpenWriteAsync("t", "f.csv", ".csv")).Should().BeNull();
         Func<Task> unknown = () => files.OpenReadAsync("t", [".txt"]);
         _ = await unknown.Should().ThrowAsync<ArgumentOutOfRangeException>();
         Func<Task> nullExtensions = () => files.OpenReadAsync("t", null!);
         _ = await nullExtensions.Should().ThrowAsync<ArgumentNullException>();

         string path = Path.Join(_exchangeDirectory, "data.json");
         _dialogs.SaveFileAnswer = path;
         ExchangeFile written = (await files.OpenWriteAsync("t", "data.json", ".json"))!;
         await using (written.ConfigureAwait(false))
         {
            _ = written.Extension.Should().Be(".json");
            _ = written.DisplayName.Should().Be("data.json");
            written.Stream.WriteByte(42);
         }

         _dialogs.OpenFileAnswer = path;
         using (ExchangeFile read = (await files.OpenReadAsync("t", [".json"]))!)
         {
            _ = read.Stream.ReadByte().Should().Be(42);
            _ = read.TryDiscard().Should().BeFalse("a file to import is never deleted");
         }

         _ = File.Exists(path).Should().BeTrue();
         _ = written.TryDiscard().Should().BeTrue();
         _ = File.Exists(path).Should().BeFalse();
         _ = written.TryDiscard().Should().BeTrue("nothing is left of it");

         _dialogs.OpenFileAnswer = Path.Join(_exchangeDirectory, "missing", "nope.json");
         Func<Task> missing = () => files.OpenReadAsync("t", [".json"]);
         _ = await missing.Should().ThrowAsync<IOException>();
      }

      [TestMethod]
      /*
       * An import that brings other alerts to notify changes the alerts shown
       * at once: the broker keeps the saved mask for the session, so the
       * import must make it read the mask again.
      */
      public async Task Case08_Import_RefreshesTheAlertsToNotify()
      {
         IService service = _database!.User!.AddService("Duplicated");
         IAccount a = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "shared-secret");
         IAccount b = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "shared-secret");
         a.Options = AccountOption.WarnIfDuplicatedPassword;
         b.Options = AccountOption.WarnIfDuplicatedPassword;
         _database.User.Settings.AlertsToNotify = new AlertKindList([AlertKinds.DuplicatedPasswords]);
         _database.Save();

         // As a settings save does, then the broker loads the saved mask.
         AppServices.Session.Alerts.RefreshSavedMask();
         _ = UnitTestsHelper.WaitForAlertKind(_database, AlertKinds.DuplicatedPasswords, _database.RefreshAlerts);
         _ = AppServices.Session.Alerts.GetNotifiedAlerts(AlertKinds.DuplicatedPasswords).Should().NotBeEmpty();

         // The same settings, notifying no alert, and no services. The test
         // vault has no session timeouts, which an import refuses.
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         string json = Path.Join(_exchangeDirectory, "settings.json");
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.SaveFileAnswer = json;
         await vm.ExportAsync(json: true);
         JsonObject export = JsonNode.Parse(File.ReadAllText(json))!.AsObject();
         JsonNode settings = export["Settings"]!;
         settings["LogoutTimeout"] = 5;
         settings["CleaningClipboardTimeout"] = 30;
         settings["ShowPasswordDelay"] = 500;
         settings["AlertsToNotify"] = JsonNode.Parse(UnitTestsHelper.SerializationCenter.Serialize(new AlertKindList([])));
         _ = export.Remove("Services");
         File.WriteAllText(json, export.ToJsonString());

         _dialogs.OpenFileAnswer = json;
         await vm.ImportAsync();

         _ = _dialogs.LastError.Should().BeNull();
         _ = _database.User.Settings.AlertsToNotify.Should().BeEmpty();
         _ = AppServices.Session.Alerts.GetNotifiedAlerts(AlertKinds.DuplicatedPasswords).Should().BeEmpty();
      }

      [TestMethod]
      /*
       * After an import, the editor shows the imported settings: saving it
       * keeps them instead of writing back those it opened with.
      */
      public async Task Case09_ImportThenSave_KeepsTheImportedSettings()
      {
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         string json = Path.Join(_exchangeDirectory, "settings.json");
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.SaveFileAnswer = json;
         await vm.ExportAsync(json: true);
         JsonObject export = JsonNode.Parse(File.ReadAllText(json))!.AsObject();
         JsonNode settings = export["Settings"]!;
         settings["LogoutTimeout"] = 7;
         settings["CleaningClipboardTimeout"] = 45;
         settings["ShowPasswordDelay"] = 600;
         settings["AlertsToNotify"] = JsonNode.Parse(UnitTestsHelper.SerializationCenter.Serialize(new AlertKindList([AlertKinds.PasswordLeaked])));
         _ = export.Remove("Services");
         File.WriteAllText(json, export.ToJsonString());

         _dialogs.OpenFileAnswer = json;
         await vm.ImportAsync();

         _ = _dialogs.LastError.Should().BeNull();
         _ = vm.LogoutTimeout.Should().Be(7);
         _ = vm.NotifyPasswordLeaked.Should().BeTrue();
         _ = vm.NotifyDuplicatedPasswords.Should().BeFalse();

         await vm.SaveAsync();

         ISettings saved = _database!.User!.Settings;
         _ = saved.LogoutTimeout.Should().Be(7);
         _ = saved.CleaningClipboardTimeout.Should().Be(45);
         _ = saved.ShowPasswordDelay.Should().Be(600);
         _ = saved.AlertsToNotify.Should().Equal([AlertKinds.PasswordLeaked]);
      }

      [TestMethod]
      /*
       * The editor closes with the session (auto-logout closes the vault
       * directly) and asks only once: a Save clicked before the view is gone
       * neither asks again nor creates a vault with the typed credentials.
      */
      public async Task Case10_SessionEnd_AsksToCloseOnce_AndSaveCreatesNoVault()
      {
         AppServices.Paths = new FakeAppPaths(_exchangeDirectory);
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         IDialogViewModel<bool> dialog = vm;
         int closed = 0;
         dialog.CloseRequested += (_, _) => closed++;
         _ = vm.IsCloseRequested.Should().BeFalse();
         _ = dialog.Result.Should().BeTrue();

         _database!.Close();

         _ = closed.Should().Be(1);
         _ = vm.IsCloseRequested.Should().BeTrue();

         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         await vm.SaveAsync();

         _ = closed.Should().Be(1);
         _ = _dialogs.ShownRequests.Should().BeEmpty("no new vault is confirmed");
         _ = Directory.EnumerateFiles(_exchangeDirectory, "*.pku").Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Auto-logout closes the vault on the session timer's thread: the editor
       * asks to close on the UI thread, never from the closing thread.
      */
      public void Case12_SessionEndOffTheUiThread_AsksToCloseOnTheUiThread()
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         int closed = 0;
         vm.CloseRequested += (_, _) => closed++;

         _database!.Close();

         _ = closed.Should().Be(0, "nothing is closed from the closing thread");
         _ = vm.IsCloseRequested.Should().BeFalse();

         ui.RunPending();

         _ = closed.Should().Be(1);
         _ = vm.IsCloseRequested.Should().BeTrue();
      }

      [TestMethod]
      /*
       * The settings belong to the vault whose credentials were typed, never to the one that is
       * open by then: once another vault is the session's, they ask and write nothing.
      */
      public async Task Case11_Settings_BelongToTheVaultOfTheirAccess()
      {
         UserSettingsAccess access = ViewModelTestServices.GetSettingsAccess();
         IDatabase other = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), RenamedUsername);
         int timeout = _database!.User!.Settings.LogoutTimeout;
         int otherTimeout = other.User!.Settings.LogoutTimeout;
         AppServices.Session.EndSession(closeDatabase: false);
         AppServices.Session.StartSession(other);
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _dialogs.ConfirmAnswer = DialogResult.Yes;

         using UserSettingsViewModel vm = new(access);
         _ = vm.Username.Should().Be(TestUsername);
         vm.LogoutTimeout = Math.Max(timeout, otherTimeout) + 1;
         await vm.SaveAsync();
         await vm.DeleteAsync();

         _ = _dialogs.ShownRequests.Should().BeEmpty();
         _ = _dialogs.ConfirmCount.Should().Be(0);
         _ = _database.User.Settings.LogoutTimeout.Should().Be(timeout);
         _ = other.User.Settings.LogoutTimeout.Should().Be(otherTimeout);
         _database.Close();
      }

      [TestMethod]
      /*
       * Auto-logout closes the vault between the gate and the settings, before the host
       * ends the session: they close at once, never offering to create a vault.
      */
      public async Task Case13_VaultClosedBeforeTheSettingsOpen_AsksToClose_AndCreatesNoVault()
      {
         AppServices.Paths = new FakeAppPaths(_exchangeDirectory);
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         UserSettingsAccess access = ViewModelTestServices.GetSettingsAccess();
         _database!.Close();

         using UserSettingsViewModel vm = new(access) { Username = RenamedUsername };
         _ = vm.IsCloseRequested.Should().BeTrue();
         vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
         await vm.SaveAsync();

         _ = _dialogs.ShownRequests.Should().BeEmpty("nothing is asked about a closed vault");
         _ = Directory.EnumerateFiles(_exchangeDirectory, "*.pku").Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Another vault is open by the time the deletion runs: only the vault whose credentials
       * were confirmed could go, and it is no longer the session's. Both files stay.
      */
      public async Task Case14_Delete_OnceAnotherVaultIsOpen_DeletesNothing()
      {
         string file = Path.GetFullPath(_database!.DatabaseFile);
         IDatabase other = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), RenamedUsername);
         string otherFile = Path.GetFullPath(other.DatabaseFile);
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         vm.CloseRequested += (_, _) =>
         {
            AppServices.Session.EndSession(closeDatabase: false);
            AppServices.Session.StartSession(other);
         };

         await vm.DeleteAsync();

         _ = _dialogs.LastError.Should().Be(Strings.Msg_SessionEndedBeforeDelete);
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = File.Exists(file).Should().BeTrue();
         _ = File.Exists(otherFile).Should().BeTrue();
         _ = AppServices.Session.Database.Should().BeSameAs(other, "its session goes on");
         _database.Close();
      }

      [TestMethod]
      [DataRow("Delete")]
      [DataRow("Rename")]
      [DataRow("SaveWarning")]
      [DataRow("ImportSavePrompt")]
      [DataRow("ImportPicker")]
      [DataRow("ExportWarning")]
      [DataRow("ExportPicker")]
      /*
       * Prompts can outlive the session, and auto-logout closes the vault on
       * the session timer's thread, before the editor's close request reaches
       * the UI thread: once a prompt is answered, the action checks the vault
       * itself, and nothing is deleted, renamed, saved, imported or exported. Only
       * an export says so: its user has just named a file, which is not there.
      */
      public async Task Case15_PromptsOutlivingTheSession_ChangeNothing(string action)
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         string vaultFile = Path.GetFullPath(_database!.DatabaseFile);
         string renamedFile = Path.Join(Path.GetDirectoryName(vaultFile), AppServices.Cryptography.GetHash(RenamedUsername) + ".pku");
         string import = Path.Join(_exchangeDirectory, "import.json");
         string export = Path.Join(_exchangeDirectory, "export.json");
         File.WriteAllText(import, "[]");
         _dialogs.OpenFileAnswer = import;
         _dialogs.SaveFileAnswer = export;
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         void closeVault() => _database!.Close();

         switch (action)
         {
            case "Delete":
               _dialogs.ConfirmAnswer = DialogResult.Yes;
               _dialogs.Showing = _ => closeVault();
               await vm.DeleteAsync();
               break;
            case "Rename":
               vm.Username = RenamedUsername;
               _dialogs.Showing = _ => closeVault();
               await vm.SaveAsync();
               break;
            case "SaveWarning":
               vm.NotifyActivityReview = vm.NotifyPasswordUpdateReminder = vm.NotifyDuplicatedPasswords = vm.NotifyPasswordLeaked = false;
               vm.NotifySecuritySettings = vm.NotifyInsufficientPasskeys = vm.NotifyWeakPasskey = vm.NotifyPasskeyLeaked = false;
               vm.NotifyWeakAccountPassword = vm.NotifyPasskeyReusedAsAccountPassword = false;
               _dialogs.Warning = closeVault;
               await vm.SaveAsync();
               _ = _dialogs.Warnings.Should().ContainSingle();
               break;
            case "ImportSavePrompt":
               _ = _database.User!.AddService("Pending service");
               _dialogs.ConfirmAnswer = DialogResult.OK;
               _dialogs.Confirming = closeVault;
               await vm.ImportAsync();
               _ = _dialogs.LastOpenFilter.Should().BeNull("no file is picked");
               break;
            case "ImportPicker":
               _dialogs.Picking = closeVault;
               await vm.ImportAsync();
               _ = _dialogs.LastOpenFilter.Should().NotBeNull();
               break;
            case "ExportWarning":
               _dialogs.ConfirmAnswer = DialogResult.Yes;
               _dialogs.Confirming = closeVault;
               await vm.ExportAsync(json: true);
               _ = _dialogs.LastSaveFilter.Should().BeNull("no file is picked");
               break;
            case "ExportPicker":
               _dialogs.ConfirmAnswer = DialogResult.Yes;
               _dialogs.Picking = closeVault;
               await vm.ExportAsync(json: true);
               _ = _dialogs.LastSaveFilter.Should().NotBeNull();
               break;
            default:
               Assert.Fail($"Unknown action: {action}");
               break;
         }

         _ = File.Exists(vaultFile).Should().BeTrue("the vault is neither deleted nor renamed");
         _ = File.Exists(renamedFile).Should().BeFalse();
         _ = File.Exists(export).Should().BeFalse("nothing is exported, and no empty file stays");
         _ = _dialogs.Infos.Should().BeEmpty("nothing is saved, imported or exported");
         _ = _dialogs.LastError.Should().Be(action == "ExportPicker" ? Strings.Msg_SessionEndedBeforeExport : null);
         _ = vm.IsCloseRequested.Should().BeFalse("the close request still waits for the UI thread");

         ui.RunPending();
         _ = vm.IsCloseRequested.Should().BeTrue();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * A prompt answered once the host closed the settings (OnClosed), or once
       * the session moved away from their vault while it stays open: nothing
       * is deleted.
      */
      public async Task Case16_DeleteAnsweredOnceClosedOrMovedAway_DeletesNothing(bool sessionMoved)
      {
         string vaultFile = Path.GetFullPath(_database!.DatabaseFile);
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         _dialogs.Showing = _ =>
         {
            if (sessionMoved)
            {
               AppServices.Session.EndSession(closeDatabase: false);
            }
            else
            {
               vm.OnClosed();
            }
         };

         await vm.DeleteAsync();

         _ = File.Exists(vaultFile).Should().BeTrue();
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = _dialogs.LastError.Should().BeNull();
         _ = _database.User.Should().NotBeNull("the vault itself was never closed");
         _database.Close();
      }

      [TestMethod]
      /*
       * The vault closes by itself while the user still reads that their credentials were
       * changed: its file is named after the new username all the same, since the login looks
       * for it there.
       */
      public async Task Case17_UsernameChange_SessionEndingDuringTheMessage_StillRenames()
      {
         string oldFile = Path.GetFullPath(_database!.DatabaseFile);
         string renamed = Path.Join(Path.GetDirectoryName(oldFile), AppServices.Cryptography.GetHash(RenamedUsername) + ".pku");
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _dialogs.Informing = _database.Close;

         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess()) { Username = RenamedUsername };
         await vm.SaveAsync();

         _ = File.Exists(renamed).Should().BeTrue();
         _ = File.Exists(oldFile).Should().BeFalse();
         _ = _dialogs.Infos.Should().ContainSingle();
         _ = _dialogs.Warnings.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Another file takes the new name before the session ends: it is left as it is, and
       * the user is told under which name their vault stays.
       */
      public async Task Case18_UsernameChange_NameTakenMeanwhile_TellsTheOldOne()
      {
         string oldFile = Path.GetFullPath(_database!.DatabaseFile);
         string taken = Path.Join(Path.GetDirectoryName(oldFile), AppServices.Cryptography.GetHash(RenamedUsername) + ".pku");
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _dialogs.Informing = () => File.WriteAllText(taken, "other");

         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess()) { Username = RenamedUsername };
         await vm.SaveAsync();

         _ = File.ReadAllText(taken).Should().Be("other");
         _ = File.Exists(oldFile).Should().BeTrue();
         _ = _dialogs.Warnings.Should().ContainSingle().Which.Should()
            .Be(Strings.Format(nameof(Strings.Msg_VaultRenameKept), Environment.NewLine, oldFile));
      }

      [TestMethod]
      /*
       * Another program put its own file in place of the vault. Deleting the vault would
       * delete that file: it is refused, told, and the session goes on.
      */
      public async Task Case19_Delete_ReplacedVault_IsRefused()
      {
         string file = Path.GetFullPath(_database!.DatabaseFile);
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         DateTime ours = File.GetLastWriteTimeUtc(file);
         File.SetLastWriteTimeUtc(file, ours.AddMinutes(-5));

         await vm.DeleteAsync();

         _ = _dialogs.LastError.Should().Be(Strings.Login_VaultDeleteRefused);
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = File.Exists(file).Should().BeTrue();
         _ = AppServices.Session.User.Should().NotBeNull();

         File.SetLastWriteTimeUtc(file, ours);
      }

      [TestMethod]
      /*
       * The vault is locked right before its deletion, once every question is answered:
       * told as such, and the vault stays.
      */
      public async Task Case20_Delete_OnceTheSessionIsOver_SaysSo()
      {
         string file = Path.GetFullPath(_database!.DatabaseFile);
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         vm.CloseRequested += (_, _) => AppServices.Session.EndSession();

         await vm.DeleteAsync();

         _ = _dialogs.LastError.Should().Be(Strings.Msg_SessionEndedBeforeDelete);
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = File.Exists(file).Should().BeTrue();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The picked file cannot be opened: a folder that is gone, for instance. Told with
       * the reason, for an import as for an export, instead of nothing at all.
      */
      public async Task Case21_PickedFileThatCannotBeOpened_IsTold(bool isExport)
      {
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.OpenFileAnswer = _dialogs.SaveFileAnswer = Path.Join(_exchangeDirectory, "missing", "file.json");
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());

         await (isExport ? vm.ExportAsync(json: true) : vm.ImportAsync());

         _ = _dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_PickedFileFailed), Strings.Error_FileAccess));
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = vm.IsBusy.Should().BeFalse();
      }

      [TestMethod]
      /*
       * An import is saved at once. When the disk refuses that save, what was imported is in
       * the open vault, unsaved: the user is told that the vault could not be saved, and
       * the settings show the imported ones.
      */
      public async Task Case22_Import_VaultThatCannotBeSaved_IsTold()
      {
         AppServices.Session.EndSession();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         HookSerializationCenter serialization = new();
         _database = Database.Create(
            UnitTestsHelper.CryptographyCenter,
            serialization,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(TestUsername),
            TestUsername,
            UnitTestsHelper.GetRandomStringArray(1));
         AppServices.Session.StartSession(_database);
         IUser user = _database.User!;
         _ = user.AddService("Exported");
         (user.Settings.LogoutTimeout, user.Settings.CleaningClipboardTimeout, user.Settings.ShowPasswordDelay) = (7, 10, 500);
         _database.Save();
         _ = Directory.CreateDirectory(_exchangeDirectory);
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.OpenFileAnswer = _dialogs.SaveFileAnswer = Path.Join(_exchangeDirectory, "export.json");
         using (UserSettingsViewModel exporting = new(ViewModelTestServices.GetSettingsAccess()))
         {
            await exporting.ExportAsync(json: true);
         }

         user.DeleteService(user.Services.Single());
         user.Settings.LogoutTimeout = 3;
         _database.Save();
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         serialization.Serializing = static value => _ = value is User ? throw new IOException("full") : false;

         await vm.ImportAsync();

         serialization.Serializing = null;
         _ = _dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_SaveFailed), Strings.Error_FileAccess));
         _ = vm.LogoutTimeout.Should().Be(7);
         _ = user.Services.Should().ContainSingle();
         _ = user.HasChanged().Should().BeTrue();
      }

      [TestMethod]
      /*
       * Core deleted the vault, but another program holds the temporary file that an
       * interrupted save had left next to it: the user is told to delete that file, not
       * that the vault is still there.
      */
      public async Task Case23_Delete_LeftoverThatStays_IsTold()
      {
         string file = Path.GetFullPath(_database!.DatabaseFile);
         AppServices.Session.TrackVaultSource(_database, new HeldLeftoverSource(file));
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());

         await vm.DeleteAsync();

         _ = File.Exists(file).Should().BeFalse();
         _ = _dialogs.LastError.Should().Be(Strings.Msg_VaultLeftoverKept);
         _ = _dialogs.Infos.Should().BeEmpty();
      }

      /// <summary>A vault at a path, whose leftovers of an interrupted save cannot be deleted.</summary>
      private sealed class HeldLeftoverSource(string path) : IVaultSource
      {
         private readonly PathVaultSource _inner = new(path);

         public string WorkingPath => _inner.WorkingPath;

         public string DisplayName => _inner.DisplayName;

         public string Location => _inner.Location;

         public bool IsWorkingCopy => _inner.IsWorkingCopy;

         public string? ConflictLabel => _inner.ConflictLabel;

         public string? TakeOtherLabel() => _inner.TakeOtherLabel();

         public Task<VaultCheckoutResult> CheckoutAsync(CancellationToken cancellationToken = default)
            => _inner.CheckoutAsync(cancellationToken);

         public Task<VaultWriteBackResult> WriteBackAsync(CancellationToken cancellationToken = default)
            => _inner.WriteBackAsync(cancellationToken);

         public Task<bool> DeleteAsync(CancellationToken cancellationToken = default)
            => throw new IOException("held");

         public Task<bool> RenameAsync(string newFileName, CancellationToken cancellationToken = default)
            => _inner.RenameAsync(newFileName, cancellationToken);

         public ValueTask DisposeAsync() => _inner.DisposeAsync();
      }
   }
}
