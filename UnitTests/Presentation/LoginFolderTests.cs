using FluentAssertions;
using System.Collections.Concurrent;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The login when vaults live in a folder the user picked (Android): choosing that
   /// folder, finding a vault in it, and what is told about its last write. The openings
   /// themselves are in <see cref="LoginViewModelTests"/>.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class LoginFolderTests
   {
      private const string TEST_USERNAME = nameof(LoginFolderTests);
      private const string OTHER_FOLDER = "content://vaults/other";
      private const string OTHER_NAME = "Other";
      private const string CONFLICT_LABEL = "(conflict 2026-12-23 12-00-00).pku";

      private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

      private static FakeDialogService _dialogs => ViewModelTestServices.Dialogs;

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      /*
       * Before the first folder is chosen, a username says to choose one. The folder
       * chosen is tried first, which leaves nothing in it, then kept in the settings.
      */
      public async Task Case01_NoFolderYet_AsksForOne()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         AppSettings settings = _useSettings(string.Empty);
         using LoginViewModel viewModel = new();
         List<string> errors = [];
         viewModel.ErrorReported += (_, e) => errors.Add(e.Message);
         _ = viewModel.UsesVaultFolder.Should().BeTrue();
         _ = viewModel.NeedsVaultFolder.Should().BeTrue();

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_ChooseFolder);
         _ = errors.Should().Equal(Strings.Login_ChooseFolder);

         _dialogs.BrowseFolderAnswer = InMemoryVaultFolders.Folder;
         await viewModel.ChooseVaultFolderCommand.ExecuteAsync(null);

         _ = settings.DefaultDatabaseDirectory.Should().Be(InMemoryVaultFolders.Folder);
         _ = viewModel.NeedsVaultFolder.Should().BeFalse();
         _ = viewModel.VaultFolderName.Should().Be(InMemoryVaultFolders.FolderName);
         _ = viewModel.VaultFolderLabel.Should().Be(Strings.Format(nameof(Strings.Label_VaultFolder), InMemoryVaultFolders.FolderName));
         _ = viewModel.StatusMessage.Should().BeEmpty();
         _ = host.Folders.NamesIn().Should().BeEmpty("trying the folder leaves nothing there");
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * A folder where nothing can be written is refused with the reason, and the
       * folder used so far, if any, stays the one used. Giving up says nothing.
      */
      public async Task Case02_RefusedFolder_IsNotKept(bool hasFolder)
      {
         string used = hasFolder ? InMemoryVaultFolders.Folder : string.Empty;
         using FolderHost host = ViewModelTestServices.InstallFolderHost(hasFolder ? used : null);
         AppSettings settings = _useSettings(used);
         using LoginViewModel viewModel = new();
         host.Folders.Grant(OTHER_FOLDER);
         host.Folders.ReadOnly = true;
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await viewModel.ChooseVaultFolderCommand.ExecuteAsync(null);

         _ = viewModel.StatusMessage.Should().Be(Strings.Format(nameof(Strings.Msg_FolderRefused), Strings.Error_FolderUnreachable));
         _ = settings.DefaultDatabaseDirectory.Should().Be(used);
         _ = viewModel.NeedsVaultFolder.Should().Be(!hasFolder);
         _ = viewModel.VaultFolderName.Should().Be(hasFolder ? InMemoryVaultFolders.FolderName : string.Empty);
         _ = viewModel.IsBusy.Should().BeFalse();

         _dialogs.BrowseFolderAnswer = null;
         viewModel.Reset();
         await viewModel.ChooseVaultFolderCommand.ExecuteAsync(null);

         _ = viewModel.StatusMessage.Should().BeEmpty();
         _ = settings.DefaultDatabaseDirectory.Should().Be(used);
      }

      [TestMethod]
      /*
       * As on the PC, the username alone finds its vault: here in the chosen folder.
      */
      public async Task Case03_UsernameFindsTheVaultOfTheFolder()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         string passkey = host.PutVaultOf(TEST_USERNAME);
         using LoginViewModel viewModel = new();

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);

         _ = viewModel.DatabaseOpened.Should().BeTrue();
         _ = viewModel.VaultFileName.Should().Be(FolderHost.NameOf(TEST_USERNAME));
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_EnterPasskeys);
         _ = (await _submitAsync(viewModel, passkey)).Should().BeTrue();

         viewModel.Reset();
      }

      [TestMethod]
      /*
       * No vault for this username: told with the name of the folder, never its
       * address, which would mean nothing to the user.
      */
      public async Task Case04_VaultGone_IsSaidWithTheFoldersName()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.Put("other.pku", TestVault.Build("other"));
         using LoginViewModel viewModel = new();

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(
            Strings.Format(nameof(Strings.Login_NoVaultForUsername), InMemoryVaultFolders.FolderName, Strings.Login_OpenVault));
      }

      [TestMethod]
      /*
       * The device withdrew the access to the folder: the login says so. Choosing the
       * same folder again gives the access back, and the vault opens.
      */
      public async Task Case05_AccessWithdrawn_SaysToChooseTheFolderAgain()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         _ = host.PutVaultOf(TEST_USERNAME);
         _ = _useSettings(InMemoryVaultFolders.Folder);
         host.Folders.Withdraw(InMemoryVaultFolders.Folder);
         using LoginViewModel viewModel = new();

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(Strings.Format(nameof(Strings.Login_OpenFailed), Strings.Error_FolderAccessLost));
         _ = viewModel.VaultFolderName.Should().BeEmpty("the device no longer tells it");

         _dialogs.Picking = () => host.Folders.Grant(InMemoryVaultFolders.Folder);
         _dialogs.BrowseFolderAnswer = InMemoryVaultFolders.Folder;
         await viewModel.ChooseVaultFolderCommand.ExecuteAsync(null);
         await viewModel.SubmitUsernameAsync(TEST_USERNAME);

         _ = viewModel.VaultFolderName.Should().Be(InMemoryVaultFolders.FolderName);
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         viewModel.Reset();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The user leaves while the folder looks for their vault: nothing opens, nothing
       * is read or left on the device, and the login can be used again.
      */
      public async Task Case06_ResetDuringTheLookup_OpensNothing(bool disposed)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         _ = host.PutVaultOf(TEST_USERNAME);
         using LoginViewModel viewModel = new();
         host.Folders.Once("List", disposed ? viewModel.Dispose : viewModel.Reset);

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = host.Folders.Calls.Should().NotContain(static call => call.StartsWith("Read", StringComparison.Ordinal));
         _ = host.PrivateCopies.Should().BeEmpty();
         if (disposed)
         {
            return;
         }

         _ = viewModel.StatusMessage.Should().BeEmpty();
         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         viewModel.Reset();
      }

      [TestMethod]
      /*
       * The folder is slow to take the last changes: the login says that they are on
       * their way, until they arrived.
      */
      public async Task Case07_SlowFolderAfterTheClose_IsShownUntilDone()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         using ManualResetEventSlim folderAnswers = new();
         using LoginViewModel viewModel = new();
         await _logInAsync(viewModel, host);
         _ = viewModel.User!.AddService("New");
         host.Folders.Gate = folderAnswers;

         viewModel.Reset();

         _ = viewModel.StatusMessage.Should().Be(Strings.Login_WritingToFolder);

         folderAnswers.Set();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = SpinWait.SpinUntil(() => viewModel.StatusMessage.Length == 0, _patience).Should().BeTrue();
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * On the PC, where a vault is a file, the login shows nothing new: from an
       * unknown username to a missing vault, its host hears the same changes in the
       * same order as before the folders came.
      */
      public async Task Case08_PathHost_RaisesTheSameChangesAsBefore()
      {
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         string[] passkeys = ["one", "two"];
         UnitTestsHelper.CreateTestDatabase(passkeys, TEST_USERNAME).Close();
         ViewModelTestServices.InstallLogin(UnitTestsHelper.ComputeDatabaseFileDirectory(TEST_USERNAME));
         using LoginViewModel viewModel = new();
         List<string> changes = [];
         viewModel.PropertyChanged += (_, e) => changes.Add(
            e.PropertyName is nameof(viewModel.StatusMessage) ? $"[{viewModel.StatusMessage}]" : e.PropertyName!);
         viewModel.ErrorReported += (_, e) => changes.Add($"error [{e.Message}]");
         viewModel.CredentialsReset += (_, _) => changes.Add("reset");
         viewModel.LoggedIn += (_, _) => changes.Add("logged in");
         viewModel.SessionEnded += (_, _) => changes.Add("session ended");

         _ = viewModel.UsesVaultFolder.Should().BeFalse();
         _ = viewModel.NeedsVaultFolder.Should().BeFalse();
         _ = viewModel.VaultFolderLabel.Should().BeEmpty();
         _ = viewModel.Unsent.Should().BeNull();

         string missing = Strings.Format(
            nameof(Strings.Login_NoVaultForUsername),
            UnitTestsHelper.ComputeDatabaseFileDirectory(TEST_USERNAME),
            Strings.Login_OpenVault);
         await viewModel.SubmitUsernameAsync("nobody");
         _ = _take(changes).Should().Equal($"[{missing}]", $"error [{missing}]");

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = _take(changes).Should().Equal(
         [
            "IsBusy", "IsIdle", "MenusEnabled", $"[{Strings.Login_Opening}]",
            "DatabaseOpened", "CredentialsLabel", "MenusEnabled", "VaultFileName", "DatabaseLabel", $"[{Strings.Login_EnterPasskeys}]",
            "IsBusy", "IsIdle", "MenusEnabled", "Title",
         ]);

         _ = await _submitAsync(viewModel, passkeys[0]);
         _ = _take(changes).Should().Equal(
         [
            "Title", "IsBusy", "IsIdle", "MenusEnabled", $"[{Strings.Login_CheckingPasskey}]",
            "IsBusy", "IsIdle", "MenusEnabled", "IsLoggedIn", $"[{Strings.Login_NextPasskey}]", "Title",
         ]);

         _ = await _submitAsync(viewModel, passkeys[1]);
         _ = _take(changes).Should().Equal(
         [
            "Title", "IsBusy", "IsIdle", "MenusEnabled", $"[{Strings.Login_CheckingPasskey}]",
            "IsBusy", "IsIdle", "MenusEnabled", "IsLoggedIn", "[]", "logged in",
         ]);

         viewModel.Reset();
         _ = _take(changes).Should().Equal(
         [
            "VaultFileName", "DatabaseLabel", "DatabaseOpened", "CredentialsLabel", "IsLoggedIn", "MenusEnabled",
            "session ended", "reset",
         ]);

         viewModel.SelectVault(UnitTestsHelper.ComputeDatabaseFilePath(TEST_USERNAME), "picked.pku");
         string[] picked =
         [
            "DatabaseOpened", "CredentialsLabel", "IsLoggedIn", "MenusEnabled", "reset",
            "SelectedVaultName", "HasSelectedVault", "SelectedVaultLabel", "VaultFileName", "DatabaseLabel",
            $"[{Strings.Login_EnterVaultUsername}]",
         ];
         _ = _take(changes).Should().Equal(picked);

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = _take(changes).Should().Equal(
         [
            "IsBusy", "IsIdle", "MenusEnabled", $"[{Strings.Login_Opening}]",
            "DatabaseOpened", "CredentialsLabel", "MenusEnabled", $"[{Strings.Login_EnterPasskeys}]",
            "IsBusy", "IsIdle", "MenusEnabled", "Title",
         ]);

         viewModel.Reset();
         _ = _take(changes).Should().Equal(
         [
            "Title", "DatabaseOpened", "CredentialsLabel", "IsLoggedIn", "MenusEnabled",
            "SelectedVaultName", "HasSelectedVault", "SelectedVaultLabel", "VaultFileName", "DatabaseLabel",
            "session ended", "[]", "reset",
         ]);

         viewModel.SelectVault("./missing.pku", "missing.pku");
         _ = _take(changes).Should().Equal(picked);

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         string failure = Strings.Format(nameof(Strings.Login_OpenFailed), Strings.Error_FileAccess);
         _ = _take(changes).Should().Equal(
         [
            "IsBusy", "IsIdle", "MenusEnabled", $"[{Strings.Login_Opening}]",
            $"[{failure}]", $"error [{failure}]",
            "IsBusy", "IsIdle", "MenusEnabled",
         ]);

         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
      }

      [TestMethod]
      /*
       * The settings cannot be written: the folder just chosen is used all the same,
       * and the login says that it will have to be chosen again next time.
      */
      public async Task Case09_FolderThatCannotBeNoted_IsUsedMeanwhile()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         _ = host.PutVaultOf(TEST_USERNAME);
         AppServices.Settings = new InMemorySettingsStore(new AppSettings()) { Saving = static () => throw new UnauthorizedAccessException() };
         using LoginViewModel viewModel = new();
         _dialogs.BrowseFolderAnswer = InMemoryVaultFolders.Folder;

         await viewModel.ChooseVaultFolderCommand.ExecuteAsync(null);

         _ = viewModel.StatusMessage.Should().Be(Strings.Format(nameof(Strings.Msg_FolderNotKept), Strings.Error_AccessDenied));
         _ = viewModel.VaultFolderName.Should().Be(InMemoryVaultFolders.FolderName);
         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         viewModel.Reset();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * "Open vault" shows the vaults of the folder instead of a file picker. The one
       * picked waits for its username, and a folder chosen on the way is shown too.
       * Picking nothing changes nothing.
      */
      public async Task Case10_OpenVault_ShowsTheVaultsOfTheFolder(bool isFirstFolder)
      {
         const string FILE = "chosen name.pku";
         using FolderHost host = ViewModelTestServices.InstallFolderHost(isFirstFolder ? null : InMemoryVaultFolders.Folder);
         string passkey = host.PutVaultOf(TEST_USERNAME, FILE);
         AppSettings settings = _useSettings(isFirstFolder ? string.Empty : InMemoryVaultFolders.Folder);
         _dialogs.ViewResults[typeof(PickVaultRequest)] = new PickedVault(host.Vaults.Locate(InMemoryVaultFolders.Folder, FILE), FILE);
         _dialogs.Showing = _ => settings.DefaultDatabaseDirectory = InMemoryVaultFolders.Folder;
         using LoginViewModel viewModel = new();

         await viewModel.OpenVaultCommand.ExecuteAsync(null);

         _ = viewModel.SelectedVaultName.Should().Be(FILE);
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_EnterVaultUsername);
         _ = viewModel.NeedsVaultFolder.Should().BeFalse();
         _ = viewModel.VaultFolderName.Should().Be(InMemoryVaultFolders.FolderName);
         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = (await _submitAsync(viewModel, passkey)).Should().BeTrue();

         viewModel.Reset();
         _dialogs.ViewResults.Clear();
         await viewModel.OpenVaultCommand.ExecuteAsync(null);

         _ = viewModel.HasSelectedVault.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The folder cannot be reached for the last write: the login says it, then
       * lists the vault that waits on the device, and still names the folder. The
       * next opening uses those changes, says so, and the vault leaves the list once
       * it is sent.
      */
      public async Task Case11_LastWriteFails_IsListedUntilItIsSent()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         using ManualResetEventSlim folderAnswers = new();
         using LoginViewModel viewModel = new();
         await _logInAsync(viewModel, host);
         _ = viewModel.User!.AddService("New");
         host.Folders.Offline = true;
         host.Folders.Gate = folderAnswers;

         viewModel.Reset();
         folderAnswers.Set();

         _ = SpinWait.SpinUntil(() => viewModel.Unsent!.HasItems, _patience).Should().BeTrue();
         _ = viewModel.StatusMessage.Should().Be(
            Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FolderUnreachable));
         _ = viewModel.Unsent!.Items.Should().ContainSingle().Which.Text.Should().Be(
            Strings.Format(nameof(Strings.Login_Unsent), InMemoryVaultFolders.FolderName, Strings.Error_FolderUnreachable));
         _ = viewModel.VaultFolderName.Should().Be(InMemoryVaultFolders.FolderName);

         viewModel.Reset();
         _ = SpinWait.SpinUntil(() => viewModel.StatusMessage.Length == 0, _patience).Should().BeTrue("the list tells it from now on");

         host.Folders.Offline = false;
         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = viewModel.StatusMessage.Should().Be($"{Strings.Login_RecoveredLocalChanges} {Strings.Login_EnterPasskeys}");
         _ = SpinWait.SpinUntil(() => !viewModel.Unsent.HasItems, _patience).Should().BeTrue();

         viewModel.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
      }

      [TestMethod]
      /*
       * The user gives up on an opening that had already put their older changes next
       * to a newer vault, as a conflict copy: they are told all the same, since
       * nothing else will ever tell where these changes went.
      */
      public async Task Case12_AbandonedOpening_StillTellsItsConflictCopy()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         _ = host.PutVaultOf(TEST_USERNAME, FolderHost.Vault);
         byte[] vault = host.Folders.Peek(FolderHost.Vault)!;
         host.Folders.Put(FolderHost.Vault, TestVault.Build("before"));
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         host.Folders.Put(FolderHost.Vault, vault);
         using LoginViewModel viewModel = new();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         host.Folders.Once("GetDisplayName", viewModel.Reset);

         viewModel.SelectVault(host.Vaults.Locate(InMemoryVaultFolders.Folder, FolderHost.Vault), FolderHost.Vault);
         await viewModel.SubmitUsernameAsync(TEST_USERNAME);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(
            Strings.Format(nameof(Strings.Login_StaleCopyKeptAsConflict), CONFLICT_LABEL));
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Creating a user is another way to choose the first folder: once its view
       * closes, the login shows that folder.
      */
      public async Task Case13_FolderChosenForANewUser_IsShown()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         AppSettings settings = _useSettings(string.Empty);
         using LoginViewModel viewModel = new();
         _dialogs.Showing = _ => settings.DefaultDatabaseDirectory = InMemoryVaultFolders.Folder;

         await viewModel.NewUserCommand.ExecuteAsync(null);

         _ = viewModel.NeedsVaultFolder.Should().BeFalse();
         _ = viewModel.VaultFolderName.Should().Be(InMemoryVaultFolders.FolderName);
      }

      [TestMethod]
      /*
       * The folder is still receiving the last changes when the user types a username
       * that has no vault. What becomes of these changes, here a conflict copy, is
       * known during the lookup. It is told with the result of the lookup, and stays
       * until the next username, since nothing else will ever tell it.
      */
      public async Task Case14_NewsDuringALookup_AreToldWithItsResult()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         using ManualResetEventSlim folderAnswers = new();
         using LoginViewModel viewModel = new();
         List<string> errors = [];
         viewModel.ErrorReported += (_, e) => errors.Add(e.Message);
         await _closeWhileTheVaultChangedElsewhereAsync(viewModel, host, folderAnswers);

         Task lookup = viewModel.SubmitUsernameAsync("nobody");
         _ = viewModel.IsBusy.Should().BeTrue();
         folderAnswers.Set();
         await lookup;

         string missing = Strings.Format(nameof(Strings.Login_NoVaultForUsername), InMemoryVaultFolders.FolderName, Strings.Login_OpenVault);
         string copy = Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL);
         _ = viewModel.StatusMessage.Should().Be($"{missing} {copy}");
         _ = errors.Should().Equal($"{missing} {copy}");

         viewModel.Reset();
         _ = viewModel.StatusMessage.Should().Be(copy);
         await viewModel.SubmitUsernameAsync("nobody");
         _ = viewModel.StatusMessage.Should().Be(missing);
      }

      [TestMethod]
      [DataRow("gives up on a folder")]
      [DataRow("picks a folder")]
      [DataRow("picks a vault")]
      [DataRow("had picked a vault")]
      /*
       * The same, while the picker of a folder or the list of the vaults covers the
       * login. Whatever the user does there, or did before, the login tells it once it
       * is seen again.
      */
      public async Task Case15_NewsBehindAPicker_AreToldAfterIt(string answer)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         _ = _useSettings(InMemoryVaultFolders.Folder);
         using ManualResetEventSlim folderAnswers = new();
         using LoginViewModel viewModel = new();
         await _closeWhileTheVaultChangedElsewhereAsync(viewModel, host, folderAnswers);
         string file = FolderHost.NameOf(TEST_USERNAME);
         host.Folders.Grant(OTHER_FOLDER);
         string vault = host.Vaults.Locate(InMemoryVaultFolders.Folder, file);
         _dialogs.BrowseFolderAnswer = answer == "picks a folder" ? OTHER_FOLDER : null;
         _dialogs.ViewResults[typeof(PickVaultRequest)] = new PickedVault(vault, file);
         if (answer == "had picked a vault")
         {
            viewModel.SelectVault(vault, file);
         }

         void letItEnd()
         {
            folderAnswers.Set();
            _ = AppServices.Session.FlushWriteBacksAsync(_patience).GetAwaiter().GetResult().Should().BeTrue();
         }

         _dialogs.Picking = letItEnd;
         _dialogs.Showing = _ => letItEnd();
         bool isVault = answer == "picks a vault";
         await (isVault ? viewModel.OpenVaultCommand : viewModel.ChooseVaultFolderCommand).ExecuteAsync(null);

         string copy = Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL);
         _ = viewModel.HasSelectedVault.Should().Be(isVault || answer == "had picked a vault");
         _ = viewModel.VaultFolderName.Should().Be(answer == "picks a folder" ? OTHER_NAME : InMemoryVaultFolders.FolderName);
         _ = viewModel.StatusMessage.Should().Be(isVault ? $"{copy} {Strings.Login_EnterVaultUsername}" : copy);
      }

      [TestMethod]
      [DataRow(OTHER_FOLDER, OTHER_NAME)]
      [DataRow("content://vaults/lost", "")]
      [DataRow("", "")]
      /*
       * The settings are at hand in an open vault too. Once it closes, the login shows
       * the folder they name by then, not the former one, or asks for one again.
      */
      public async Task Case16_FolderChangedInAVault_IsShownOnceItCloses(string folder, string name)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         host.Folders.Grant(OTHER_FOLDER);
         AppSettings settings = _useSettings(InMemoryVaultFolders.Folder);
         using LoginViewModel viewModel = new();
         await _logInAsync(viewModel, host);
         _ = viewModel.VaultFolderName.Should().Be(InMemoryVaultFolders.FolderName);
         settings.DefaultDatabaseDirectory = folder;
         bool isAsked = false;
         viewModel.PropertyChanged += (_, e) => isAsked |= e.PropertyName == nameof(viewModel.NeedsVaultFolder);

         viewModel.Reset();

         _ = isAsked.Should().BeTrue();
         _ = viewModel.NeedsVaultFolder.Should().Be(folder.Length == 0);
         _ = SpinWait.SpinUntil(() => viewModel.VaultFolderName == name, _patience).Should().BeTrue();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
      }

      [TestMethod]
      /*
       * The last changes could be written nowhere: another program changed the private
       * copy, and the folder does not answer. The login says that they may be lost,
       * never that they are safe on this device. Its list tells what the folder lacks:
       * the save before.
      */
      public async Task Case17_LastChangesWrittenNowhere_AreNotSaidToBeOnTheDevice()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         using LoginViewModel viewModel = new();
         await _logInAsync(viewModel, host);
         ConcurrentQueue<string> told = [];
         viewModel.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(viewModel.StatusMessage))
            {
               told.Enqueue(viewModel.StatusMessage);
            }
         };
         host.Folders.Offline = true;
         _ = viewModel.User!.AddService("New");
         viewModel.Database!.Save();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         string file = viewModel.Database.DatabaseFile;
         File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-5));
         _ = viewModel.User.AddService("Newer");

         viewModel.Reset();

         string lost = Strings.Format(nameof(Strings.Login_CloseFailed), Strings.Error_VaultReplaced);
         _ = SpinWait.SpinUntil(() => viewModel.Unsent!.HasItems, _patience).Should().BeTrue();
         _ = viewModel.StatusMessage.Should().Be(lost);
         _ = viewModel.HasCloseFailure.Should().BeTrue();
         _ = told.Should().NotContain(static message => message.Contains(Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FolderUnreachable), StringComparison.Ordinal));
         _ = viewModel.Unsent!.Items.Should().ContainSingle();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * A vault that its folder could not take goes to another one. When that folder
       * becomes the usual one, since there was none or since the user agrees, the
       * login shows it.
      */
      public async Task Case18_UsualFolderChangedByAMove_IsShown(bool hasFolder)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         AppSettings settings = _useSettings(hasFolder ? InMemoryVaultFolders.Folder : string.Empty);
         host.Folders.Put(FolderHost.Vault, TestVault.Build("old"));
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         host.Folders.Grant(OTHER_FOLDER);
         using LoginViewModel viewModel = new();
         _ = SpinWait.SpinUntil(() => viewModel.Unsent!.HasItems, _patience).Should().BeTrue();
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;
         _dialogs.ConfirmAnswer = DialogResult.Yes;

         await viewModel.Unsent!.MoveCommand.ExecuteAsync(viewModel.Unsent.Items.Single());

         _ = settings.DefaultDatabaseDirectory.Should().Be(OTHER_FOLDER);
         _ = _dialogs.ConfirmCount.Should().Be(hasFolder ? 1 : 0);
         _ = viewModel.NeedsVaultFolder.Should().BeFalse();
         _ = SpinWait.SpinUntil(() => viewModel.VaultFolderName == OTHER_NAME, _patience).Should().BeTrue();
      }

      [TestMethod]
      /*
       * Somebody else can have named the vault: a character that turns the text around shows as
       * its code, before the login and after, and the folder still finds the file by its name.
      */
      public async Task Case19_NameThatTurnsTheTextAround_ShowsItsCode()
      {
         const string FILE = "a\u202Ecilbup.pku";
         const string SHOWN = "a[U+202E]cilbup.pku";
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         string passkey = host.PutVaultOf(TEST_USERNAME, FILE);
         _dialogs.ViewResults[typeof(PickVaultRequest)] = new PickedVault(host.Vaults.Locate(InMemoryVaultFolders.Folder, FILE), FILE);
         using LoginViewModel viewModel = new();

         await viewModel.OpenVaultCommand.ExecuteAsync(null);

         _ = viewModel.SelectedVaultName.Should().Be(SHOWN);
         _ = viewModel.VaultFileName.Should().Be(SHOWN);

         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = (await _submitAsync(viewModel, passkey)).Should().BeTrue();

         _ = viewModel.VaultFileName.Should().Be(SHOWN);

         viewModel.Reset();
      }

      private static AppSettings _useSettings(string folder)
      {
         AppSettings settings = new() { DefaultDatabaseDirectory = folder };
         AppServices.Settings = new InMemorySettingsStore(settings);

         return settings;
      }

      private static async Task _logInAsync(LoginViewModel viewModel, FolderHost host)
      {
         string passkey = host.PutVaultOf(TEST_USERNAME);
         await viewModel.SubmitUsernameAsync(TEST_USERNAME);
         _ = (await _submitAsync(viewModel, passkey)).Should().BeTrue();
      }

      /// <summary>
      /// Closes a changed vault that another device changed too. The folder takes its last
      /// changes, in a conflict copy, once <paramref name="folderAnswers"/> is set.
      /// </summary>
      private static async Task _closeWhileTheVaultChangedElsewhereAsync(LoginViewModel viewModel, FolderHost host, ManualResetEventSlim folderAnswers)
      {
         await _logInAsync(viewModel, host);
         _ = viewModel.User!.AddService("New");
         host.OverwriteElsewhere("theirs", fileName: FolderHost.NameOf(TEST_USERNAME));
         host.Folders.Gate = folderAnswers;
         viewModel.Reset();
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_WritingToFolder);
      }

      private static Task<bool> _submitAsync(LoginViewModel viewModel, string passkey)
         => viewModel.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey });

      /// <summary>The changes heard since the last call.</summary>
      private static List<string> _take(List<string> changes)
      {
         List<string> taken = [.. changes];
         changes.Clear();

         return taken;
      }
   }
}
