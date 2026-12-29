using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The vaults the login lists while their last changes are on this device only:
   /// why, trying again, and sending them to another folder. Each case starts with a
   /// vault "old" in the folder, whose private copy holds "unsent".
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class UnsentVaultsViewModelTests
   {
      private const string OTHER_FOLDER = "content://vaults/other";
      private const string OTHER_NAME = "Other";

      private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

      private static FakeDialogService _dialogs => ViewModelTestServices.Dialogs;

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      /*
       * What could not be sent when the app started is listed with the reason. The
       * login's view can be created again meanwhile: the next one lists it too.
      */
      public async Task Case01_UnsentCopy_IsListedWithItsReason()
      {
         using FolderHost host = await _hostWithUnsentAsync();
         host.Folders.Revoked = true;
         host.Vaults.SendUnsentAtStart();
         _ = await host.Vaults.StartReport!;

         using UnsentVaultsViewModel viewModel = new(host.Vaults);

         _ = viewModel.HasItems.Should().BeTrue();
         _ = viewModel.Items.Should().ContainSingle().Which.Text.Should().Be(
            Strings.Format(nameof(Strings.Login_Unsent), InMemoryVaultFolders.FolderName, Strings.Error_FolderAccessLost));
         _ = viewModel.HasNews.Should().BeFalse();
         _ = viewModel.HasProblem.Should().BeFalse();

         using UnsentVaultsViewModel next = new(host.Vaults);
         _ = SpinWait.SpinUntil(() => next.HasItems, _patience).Should().BeTrue();
      }

      [TestMethod]
      /*
       * Retry sends the changes once the folder answers. What happened to the vault
       * meanwhile is told until the user closes it: here it had left the folder.
      */
      public async Task Case02_Retry_SendsAndClears()
      {
         using FolderHost host = await _hostWithUnsentAsync();
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         host.Folders.Offline = true;

         await viewModel.RetryCommand.ExecuteAsync(null);

         _ = viewModel.HasItems.Should().BeTrue();
         _ = viewModel.IsBusy.Should().BeFalse();

         host.Folders.Offline = false;
         host.RemoveElsewhere();
         await viewModel.RetryCommand.ExecuteAsync(null);

         _ = viewModel.HasItems.Should().BeFalse();
         _ = viewModel.News.Should().Be(Strings.Login_WriteBackRestored);
         _ = host.EditsIn().Should().Be("unsent");
         _ = host.PrivateCopies.Should().BeEmpty();

         viewModel.DismissNewsCommand.Execute(null);
         _ = viewModel.HasNews.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The new folder passes its trial, then fails as it receives the vault: told,
       * and the changes stay with the folder they came from, which can still take them.
      */
      public async Task Case03_Move_KeepsTheCopyWhenTheNewFolderFails()
      {
         using FolderHost host = await _hostWithUnsentAsync();
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         host.Folders.Grant(OTHER_FOLDER);
         host.Folders.Once("Create vault (new ", () => host.Folders.Offline = true);
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await viewModel.MoveCommand.ExecuteAsync(viewModel.Items.Single());

         _ = viewModel.Problem.Should().Be(
            Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FolderUnreachable));
         _ = viewModel.Items.Should().ContainSingle().Which.FolderName.Should().Be(InMemoryVaultFolders.FolderName);
         _ = host.State.PrivateEdits.Should().Equal("unsent");
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = _dialogs.ConfirmCount.Should().Be(0, "no vault went there");

         host.Folders.Offline = false;
         await viewModel.RetryCommand.ExecuteAsync(null);

         _ = viewModel.HasProblem.Should().BeFalse();
         _ = viewModel.HasItems.Should().BeFalse();
         _ = host.EditsIn().Should().Be("unsent");
         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().BeEmpty();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The folder will not come back: its vault goes to another one, which is told, and
       * nothing is left on the device. A username is still looked up in the first folder,
       * which may have an older version of the vault: the user is asked whether to use the
       * other one from now on.
      */
      public async Task Case04_Move_SendsTheVaultToAnotherFolder(bool isForAll)
      {
         using FolderHost host = await _hostWithUnsentAsync();
         AppSettings settings = _useSettings(InMemoryVaultFolders.Folder);
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         int changes = 0;
         viewModel.VaultFolderChanged += (_, _) => changes++;
         host.Folders.Grant(OTHER_FOLDER);
         host.Folders.Withdraw(InMemoryVaultFolders.Folder);
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;
         _dialogs.ConfirmAnswer = isForAll ? DialogResult.Yes : DialogResult.No;

         await viewModel.MoveCommand.ExecuteAsync(viewModel.Items.Single());

         _ = viewModel.HasItems.Should().BeFalse();
         _ = viewModel.HasProblem.Should().BeFalse();
         _ = viewModel.News.Should().Be(_moved);
         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().Equal(FolderHost.Vault);
         _ = TestVault.EditsOf(host.Folders.Peek(FolderHost.Vault, OTHER_FOLDER)).Should().Be("unsent");
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = _dialogs.ConfirmCount.Should().Be(1);
         _ = settings.DefaultDatabaseDirectory.Should().Be(isForAll ? OTHER_FOLDER : InMemoryVaultFolders.Folder);
         _ = changes.Should().Be(isForAll ? 1 : 0);
      }

      [TestMethod]
      [DataRow("nothing picked")]
      [DataRow("folder refused")]
      [DataRow("not a vault")]
      /*
       * Without a usable folder, or a vault to move, the changes stay where they are.
       * Only a refused folder has something to tell.
      */
      public async Task Case05_MoveNowhere_ChangesNothing(string reason)
      {
         using FolderHost host = await _hostWithUnsentAsync();
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         host.Folders.Grant(OTHER_FOLDER);
         host.Folders.ReadOnly = reason == "folder refused";
         _dialogs.BrowseFolderAnswer = reason == "nothing picked" ? null : OTHER_FOLDER;

         _ = viewModel.MoveCommand.CanExecute(null).Should().BeFalse();
         await viewModel.MoveCommand.ExecuteAsync(reason == "not a vault" ? "?" : viewModel.Items.Single());

         _ = viewModel.Problem.Should().Be(reason == "folder refused"
            ? Strings.Format(nameof(Strings.Msg_FolderRefused), Strings.Error_FolderUnreachable)
            : string.Empty);
         _ = viewModel.HasItems.Should().BeTrue();
         _ = host.State.PrivateEdits.Should().Equal("unsent");
         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The private copy is damaged and its folder no longer answers: no folder can
       * ever take it. Moving it gives it up and says so, instead of listing it for
       * good, and sends nothing damaged.
      */
      public async Task Case06_MoveOfADamagedCopy_GivesItUp()
      {
         using FolderHost host = await _hostWithUnsentAsync();
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         string copy = host.PrivateCopies.Single().VaultPath;
         File.WriteAllBytes(copy, TestVault.Damage(File.ReadAllBytes(copy)));
         host.Folders.Withdraw(InMemoryVaultFolders.Folder);
         host.Folders.Grant(OTHER_FOLDER);
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await viewModel.MoveCommand.ExecuteAsync(viewModel.Items.Single());

         _ = viewModel.HasItems.Should().BeFalse();
         _ = viewModel.HasProblem.Should().BeFalse();
         _ = viewModel.News.Should().Be(Strings.Login_WorkingCopyDamaged);
         _ = _dialogs.ConfirmCount.Should().Be(0, "nothing went to the other folder");
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().BeEmpty();
         _ = host.EditsIn().Should().Be("old");
      }

      [TestMethod]
      /*
       * Looking for unsent vaults fails in a way nobody planned for as the app starts:
       * the login still shows, the log keeps the failure, and Retry looks again.
      */
      public async Task Case07_FailedStart_IsLogged_AndCanBeRetried()
      {
         using FolderHost host = await _hostWithUnsentAsync();
         host.Restart();
         RecordingLog log = new();
         AppServices.Log = log;
         host.Folders.Once("KeepOnly", static () => throw new InsufficientMemoryException());
         host.Vaults.SendUnsentAtStart();
         _ = await Task.WhenAny(host.Vaults.StartReport!);

         using UnsentVaultsViewModel viewModel = new(host.Vaults);

         _ = viewModel.HasItems.Should().BeFalse();
         _ = viewModel.HasNews.Should().BeFalse();
         _ = log.Messages.Should().ContainSingle(static message => message.StartsWith("WARN", StringComparison.Ordinal));

         host.Folders.Offline = true;
         await viewModel.RetryCommand.ExecuteAsync(null);

         _ = viewModel.HasItems.Should().BeTrue();
      }

      [TestMethod]
      /*
       * The settings were lost, and the usual folder with them: the folder chosen for
       * the unsent vault becomes the usual one, where its username is looked up next.
       * Whoever shows that folder is told, and there is nothing to ask.
      */
      public async Task Case08_FirstFolderChosenByAMove_BecomesTheUsualOne()
      {
         using FolderHost host = await _hostWithUnsentAsync(folder: null);
         AppSettings settings = _useSettings(string.Empty);
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         int changes = 0;
         viewModel.VaultFolderChanged += (_, _) => changes++;
         host.Folders.Grant(OTHER_FOLDER);
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await viewModel.MoveCommand.ExecuteAsync(viewModel.Items.Single());

         _ = settings.DefaultDatabaseDirectory.Should().Be(OTHER_FOLDER);
         _ = viewModel.HasItems.Should().BeFalse();
         _ = viewModel.News.Should().Be(_moved);
         _ = changes.Should().Be(1);
         _ = _dialogs.ConfirmCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * The vault waited for another folder than the usual one, and goes to the usual one:
       * its username is looked up there already, so nothing is asked.
      */
      public async Task Case09_MoveToTheUsualFolder_AsksNothing()
      {
         using FolderHost host = await _hostWithUnsentAsync();
         host.Folders.Grant(OTHER_FOLDER);
         AppSettings settings = _useSettings(OTHER_FOLDER);
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await viewModel.MoveCommand.ExecuteAsync(viewModel.Items.Single());

         _ = viewModel.HasItems.Should().BeFalse();
         _ = viewModel.News.Should().Be(_moved);
         _ = _dialogs.ConfirmCount.Should().Be(0);
         _ = settings.DefaultDatabaseDirectory.Should().Be(OTHER_FOLDER);
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The new usual folder, the first one or not, cannot be written in the settings: the
       * vault is there all the same, and the user learns that they will have to choose the
       * folder again next time.
      */
      public async Task Case10_NewUsualFolderThatCannotBeNoted_IsTold(bool isFirst)
      {
         using FolderHost host = await _hostWithUnsentAsync(folder: null);
         AppSettings settings = new() { DefaultDatabaseDirectory = isFirst ? string.Empty : InMemoryVaultFolders.Folder };
         AppServices.Settings = new InMemorySettingsStore(settings) { Saving = static () => throw new UnauthorizedAccessException() };
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         host.Folders.Grant(OTHER_FOLDER);
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;
         _dialogs.ConfirmAnswer = DialogResult.Yes;

         await viewModel.MoveCommand.ExecuteAsync(viewModel.Items.Single());

         _ = viewModel.Problem.Should().Be(Strings.Format(nameof(Strings.Msg_FolderNotKept), Strings.Error_AccessDenied));
         _ = viewModel.News.Should().Be(_moved);
         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().Equal(FolderHost.Vault);
         _ = settings.DefaultDatabaseDirectory.Should().Be(OTHER_FOLDER, "it is used until the app stops");
      }

      [TestMethod]
      /*
       * The login goes away while the other folder receives the vault: the vault still gets
       * there, and nobody is asked anything any more.
      */
      public async Task Case11_LoginGoneDuringTheMove_AsksNothing()
      {
         using FolderHost host = await _hostWithUnsentAsync();
         AppSettings settings = _useSettings(InMemoryVaultFolders.Folder);
         using UnsentVaultsViewModel viewModel = await _listAsync(host);
         host.Folders.Grant(OTHER_FOLDER);
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         host.Folders.Once("Create vault (new ", viewModel.Dispose);

         await viewModel.MoveCommand.ExecuteAsync(viewModel.Items.Single());

         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().Equal(FolderHost.Vault);
         _ = _dialogs.ConfirmCount.Should().Be(0);
         _ = settings.DefaultDatabaseDirectory.Should().Be(InMemoryVaultFolders.Folder);
      }

      /// <summary>What tells that the vault went to the other folder.</summary>
      private static string _moved => Strings.Format(nameof(Strings.Login_VaultMoved), OTHER_NAME);

      private static AppSettings _useSettings(string folder)
      {
         AppSettings settings = new() { DefaultDatabaseDirectory = folder };
         AppServices.Settings = new InMemorySettingsStore(settings);

         return settings;
      }

      private static async Task<FolderHost> _hostWithUnsentAsync(string? folder = InMemoryVaultFolders.Folder)
      {
         FolderHost host = ViewModelTestServices.InstallFolderHost(folder);
         host.Folders.Put(FolderHost.Vault, TestVault.Build("old"));
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));

         return host;
      }

      private static async Task<UnsentVaultsViewModel> _listAsync(FolderHost host)
      {
         UnsentVaultsViewModel viewModel = new(host.Vaults);
         _ = await viewModel.RefreshAsync(send: false);
         _ = viewModel.HasItems.Should().BeTrue();

         return viewModel;
      }
   }
}
