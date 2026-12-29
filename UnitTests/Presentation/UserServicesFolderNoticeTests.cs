using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace UnitTests.Presentation
{
   /// <summary>
   /// What an open vault tells about its folder: changes that did not arrive, a folder
   /// that is slow, or a conflict copy.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class UserServicesFolderNoticeTests
   {
      private const string TEST_USERNAME = nameof(UserServicesFolderNoticeTests);

      private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);
      private static readonly string _fileName = FolderHost.NameOf(TEST_USERNAME);

      private static string _unreachable
         => Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FolderUnreachable);

      private static string _conflict
         => Strings.Format(nameof(Strings.Login_WriteBackConflict), "(conflict 2026-12-23 12-00-00).pku");

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      /*
       * A save returns once the folder has it, and there is then nothing to tell.
      */
      public async Task Case01_Save_WaitsForTheFolder()
      {
         using FolderHost host = await _openAsync();
         using UserServicesViewModel vault = new("Test");
         byte[] before = host.Folders.Peek(_fileName)!;
         _ = AppServices.Session.User!.AddService("Saved");

         await vault.SaveAsync();

         _ = host.Folders.Peek(_fileName).Should().NotEqual(before);
         _ = vault.FolderNotice!.HasText.Should().BeFalse();
         _ = vault.FolderNotice.IsBehind.Should().BeFalse();

         AppServices.Session.EndSession();
      }

      [TestMethod]
      /*
       * A folder that takes too long no longer holds the save: the notice says that it is
       * still being written, until it answers. There is nothing to retry nor to close.
      */
      public async Task Case02_SlowFolder_IsTold_ThenCleared()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         using ManualResetEventSlim folderAnswers = new();
         using FolderNoticeViewModel notice = new(TimeSpan.Zero);

         await notice.WaitForFolderAsync();
         _ = notice.HasText.Should().BeFalse("nothing is being written");

         _ = _writeAsync(folderAnswers);
         await notice.WaitForFolderAsync();

         _ = notice.Text.Should().Be(Strings.Folder_StillWriting);
         _ = notice.IsBehind.Should().BeFalse();
         _ = notice.RetryCommand.CanExecute(null).Should().BeFalse();
         _ = notice.DismissCommand.CanExecute(null).Should().BeFalse();

         folderAnswers.Set();
         _ = SpinWait.SpinUntil(() => !notice.HasText, _patience).Should().BeTrue();
      }

      [TestMethod]
      /*
       * The folder cannot be reached: the vault is saved on the device, so this is no
       * failed save, but the notice stays until a later write succeeds. It cannot be
       * closed.
      */
      public async Task Case03_Failure_StaysUntilASuccess()
      {
         using FolderHost host = await _openAsync();
         using UserServicesViewModel vault = new("Test");
         FolderNoticeViewModel notice = vault.FolderNotice!;
         byte[] before = host.Folders.Peek(_fileName)!;
         host.Folders.Offline = true;
         _ = AppServices.Session.User!.AddService("Saved");

         await _saveAsync(vault);

         _ = notice.Text.Should().Be(_unreachable);
         _ = notice.IsBehind.Should().BeTrue();
         _ = notice.DismissCommand.CanExecute(null).Should().BeFalse();
         _ = ViewModelTestServices.Dialogs.LastError.Should().BeNull();

         await notice.RetryCommand.ExecuteAsync(null);
         _ = notice.Text.Should().Be(_unreachable);

         host.Folders.Offline = false;
         await notice.RetryCommand.ExecuteAsync(null);

         _ = notice.HasText.Should().BeFalse();
         _ = notice.IsBehind.Should().BeFalse();
         _ = notice.RetryCommand.CanExecute(null).Should().BeFalse();
         _ = host.Folders.Peek(_fileName).Should().NotEqual(before);

         AppServices.Session.EndSession();
      }

      [TestMethod]
      /*
       * A conflict copy is told until the user closes the notice. A failure that comes
       * next is told with it, and stays once the conflict copy is dismissed.
      */
      public async Task Case04_ConflictCopy_StaysUntilDismissed()
      {
         using FolderHost host = await _openAsync();
         using UserServicesViewModel vault = new("Test");
         FolderNoticeViewModel notice = vault.FolderNotice!;
         host.Folders.Put(_fileName, TestVault.Build("theirs"));
         _ = AppServices.Session.User!.AddService("First");

         await _saveAsync(vault);

         _ = notice.Text.Should().Be(_conflict);
         _ = notice.IsBehind.Should().BeFalse();

         host.Folders.Offline = true;
         _ = AppServices.Session.User.AddService("Second");
         await _saveAsync(vault);
         _ = notice.Text.Should().Be($"{_conflict} {_unreachable}");

         notice.DismissCommand.Execute(null);
         _ = notice.Text.Should().Be(_unreachable);
         _ = notice.IsBehind.Should().BeTrue();

         host.Folders.Offline = false;
         await notice.RetryCommand.ExecuteAsync(null);
         _ = notice.HasText.Should().BeFalse();

         AppServices.Session.EndSession();
      }

      [TestMethod]
      /*
       * The folder is slow, then fails: the notice changes from one to the other.
      */
      public async Task Case05_SlowFolderThatFails_TellsTheFailure()
      {
         using FolderHost host = await _openAsync();
         using ManualResetEventSlim folderAnswers = new();
         using FolderNoticeViewModel notice = new(TimeSpan.Zero);
         host.Folders.Gate = folderAnswers;
         _ = AppServices.Session.User!.AddService("Saved");
         AppServices.Session.Database!.Save();

         await notice.WaitForFolderAsync();
         _ = notice.Text.Should().Be(Strings.Folder_StillWriting);

         host.Folders.Offline = true;
         folderAnswers.Set();
         _ = SpinWait.SpinUntil(() => notice.Text == _unreachable, _patience).Should().BeTrue();

         host.Folders.Offline = false;
         AppServices.Session.EndSession();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue("the last write uses the gate too");
      }

      [TestMethod]
      /*
       * Two saves in a row, both slow: the notice stays until the second one arrived.
      */
      public async Task Case06_TwoSlowWrites_AreToldUntilTheLastOne()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         using ManualResetEventSlim firstEnds = new();
         using ManualResetEventSlim secondEnds = new();
         using FolderNoticeViewModel notice = new(TimeSpan.Zero);
         Task first = _writeAsync(firstEnds);
         await notice.WaitForFolderAsync();
         _ = _writeAsync(secondEnds);
         await notice.WaitForFolderAsync();

         firstEnds.Set();
         await first;
         _ = SpinWait.SpinUntil(() => !notice.HasText, TimeSpan.FromMilliseconds(200)).Should().BeFalse("the second one still runs");

         secondEnds.Set();
         _ = SpinWait.SpinUntil(() => !notice.HasText, _patience).Should().BeTrue();
      }

      [TestMethod]
      /*
       * How the last write of a session ended is for the login to tell. On the PC, where
       * a vault is a file, there is no folder to tell about.
      */
      public async Task Case07_OnlyAnOpenVaultHasAFolderToTellAbout()
      {
         using (FolderHost host = await _openAsync())
         {
            using UserServicesViewModel vault = new("Test");
            _ = AppServices.Session.User!.AddService("Unsaved");
            host.Folders.Offline = true;
            List<VaultWriteBackResult> lastWrites = [];
            AppServices.Session.WriteBackCompleted += (_, e) => lastWrites.Add(e.Result);

            AppServices.Session.EndSession();
            _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

            _ = lastWrites.Should().Equal(VaultWriteBackResult.Failed);
            _ = vault.FolderNotice!.HasText.Should().BeFalse();
            host.Folders.Offline = false;
         }

         ViewModelTestServices.Install();
         using UserServicesViewModel onThePc = new("Test");
         _ = onThePc.FolderNotice.Should().BeNull();
      }

      [TestMethod]
      /*
       * The login recovers changes that were not saved, and saves them itself, but the folder
       * does not take them. The view of the vault, which opens after that, tells it from the
       * start, in the language of the vault, and can try again.
      */
      public async Task Case08_FailureDuringTheLogin_IsToldByTheVault()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         string passkey = host.PutVaultOf(TEST_USERNAME);
         using LoginViewModel login = new();
         await _logInAsync(login, passkey);
         login.User!.Settings.Language = "fr";
         login.Database!.Save();
         _ = login.User.AddService("Recovered");
         login.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         string inEnglish = _unreachable;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.Confirming = () => host.Folders.Offline = true;

         await _logInAsync(login, passkey);
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         // As the shell does before it shows the vault.
         AppServices.Session.ApplySessionLanguage();
         using UserServicesViewModel vault = new("Test");

         _ = login.User!.Services.Should().ContainSingle();
         FolderNoticeViewModel notice = vault.FolderNotice!;
         _ = notice.Text.Should().Be(_unreachable).And.NotBe(inEnglish);
         _ = notice.IsBehind.Should().BeTrue();

         host.Folders.Offline = false;
         await notice.RetryCommand.ExecuteAsync(null);
         _ = notice.HasText.Should().BeFalse();
         _ = notice.IsBehind.Should().BeFalse();

         login.Reset();
      }

      [TestMethod]
      /*
       * The same save finds that the vault was changed elsewhere while the login asked its
       * question: it makes a conflict copy. The folder lacks nothing, so the view of the
       * vault has nothing to try again. The login tells the copy once it is back.
      */
      public async Task Case09_ConflictDuringTheLogin_IsNotAFailure()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         string passkey = host.PutVaultOf(TEST_USERNAME);
         using LoginViewModel login = new();
         await _logInAsync(login, passkey);
         _ = login.User!.AddService("Recovered");
         login.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.Confirming = () => host.Folders.Put(_fileName, TestVault.Build("theirs"));

         await _logInAsync(login, passkey);
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         using (UserServicesViewModel vault = new("Test"))
         {
            _ = vault.FolderNotice!.IsBehind.Should().BeFalse();
         }

         login.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = login.StatusMessage.Should().Be(_conflict);
      }

      /// <summary>A session open on the user's vault, whose opening is over in the folder too.</summary>
      private static async Task<FolderHost> _openAsync()
      {
         FolderHost host = ViewModelTestServices.InstallFolderHost();
         string passkey = host.PutVaultOf(TEST_USERNAME);
         await _logInAsync(new LoginViewModel(), passkey);
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         return host;
      }

      private static async Task _logInAsync(LoginViewModel login, string passkey)
      {
         await login.SubmitUsernameAsync(TEST_USERNAME);
         _ = (await login.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey })).Should().BeTrue();
      }

      /// <summary>Saves, then waits for the folder for as long as it takes: this machine can be slow too.</summary>
      private static async Task _saveAsync(UserServicesViewModel vault)
      {
         await vault.SaveAsync();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = SpinWait.SpinUntil(
            () => !vault.FolderNotice!.Text.Contains(Strings.Folder_StillWriting, StringComparison.Ordinal),
            _patience).Should().BeTrue();
      }

      /// <summary>A write to the folder that lasts until <paramref name="ends"/> is set.</summary>
      private static Task _writeAsync(ManualResetEventSlim ends)
         => AppServices.Session.RunSourceOperationAsync(() => Task.Run(() =>
         {
            ends.Wait();
            return true;
         }));
   }
}
