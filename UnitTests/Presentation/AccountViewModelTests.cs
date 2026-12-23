using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class AccountViewModelTests
   {
      private const string TestUsername = nameof(AccountViewModelTests);

      private IDatabase? _database;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();

         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _database = UnitTestsHelper.CreateTestDatabase(passkeys, TestUsername);
         AppServices.Session.StartSession(_database);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _database = null;
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
      }

      [TestMethod]
      /*
       * Editing Password through the VM must queue an alert scan so duplicate /
       * weak / leak menus update without waiting for Save.
      */
      public void Case01_PasswordEdit_RefreshesDuplicatedPasswordAlerts()
      {
         _database!.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.DuplicatedPasswords]);

         IService service = _database.User.AddService("DupSvc");
         IAccount first = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "unique-a");
         IAccount second = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "unique-b");
         first.Options = AccountOption.WarnIfDuplicatedPassword;
         second.Options = AccountOption.WarnIfDuplicatedPassword;
         _ = UnitTestsHelper.WaitForAlerts(_database, _database.Save);

         using AccountViewModel vm = new(first);

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(
            _database,
            AlertKinds.DuplicatedPasswords,
            () => vm.Password = "unique-b");

         IAccountsAlert duplicate = alerts.OfType<IAccountsAlert>()
            .Single(w => w.Kind == AlertKinds.DuplicatedPasswords);
         _ = duplicate.Accounts.Should().BeEquivalentTo([first, second]);
      }

      [TestMethod]
      /*
       * The editor is read on a commit only, never as it is typed in: the
       * password changes once, and only when the value differs. The editor is
       * left as it is, still showing the stored password.
      */
      public void Case02_CommitPassword_ChangesThePasswordOnlyWhenTheValueDiffers()
      {
         IAccount account = _database!.User!.AddService("Commit").AddAccount("A", UnitTestsHelper.Ids("a@test"), "initial");
         using AccountViewModel vm = new(account);
         int passwordChanges = 0;
         vm.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(vm.Password))
            {
               passwordChanges++;
            }
         };
         FakeSecretInput input = new() { Value = "typed" };
         vm.AttachPasswordInput(input);

         _ = input.ReadCount.Should().Be(0, "attaching the editor reads nothing");
         _ = account.Password.Should().Be("initial");

         _ = vm.CommitPassword(input).Should().BeTrue();

         _ = account.Password.Should().Be("typed");
         _ = passwordChanges.Should().Be(1);
         _ = input.ReadCount.Should().Be(1);
         _ = input.WriteCount.Should().Be(0);
         _ = input.ClearCount.Should().Be(0);

         _ = vm.CommitPassword(input).Should().BeFalse("the value did not change");
         _ = vm.CommitPendingPassword().Should().BeFalse();
         _ = passwordChanges.Should().Be(1);
         _ = input.ReadCount.Should().Be(3);

         _ = FluentActions.Invoking(() => vm.CommitPassword(null!)).Should().Throw<ArgumentNullException>();
      }

      [TestMethod]
      /*
       * A commit that changes the password scans the alerts again, as an edit
       * of Password does (Case01).
      */
      public void Case03_CommitPassword_RefreshesTheAlerts()
      {
         _database!.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.DuplicatedPasswords]);

         IService service = _database.User.AddService("DupSvc");
         IAccount first = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "unique-a");
         IAccount second = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "unique-b");
         first.Options = AccountOption.WarnIfDuplicatedPassword;
         second.Options = AccountOption.WarnIfDuplicatedPassword;
         _ = UnitTestsHelper.WaitForAlerts(_database, _database.Save);

         using AccountViewModel vm = new(first);
         FakeSecretInput input = new() { Value = "unique-b" };

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(
            _database,
            AlertKinds.DuplicatedPasswords,
            () => _ = vm.CommitPassword(input));

         IAccountsAlert duplicate = alerts.OfType<IAccountsAlert>()
            .Single(w => w.Kind == AlertKinds.DuplicatedPasswords);
         _ = duplicate.Accounts.Should().BeEquivalentTo([first, second]);
      }

      [TestMethod]
      /*
       * Copy and QR commit the attached editor first, then copy or show the
       * committed password, with the vault's clipboard and display delays.
      */
      public async Task Case04_CopyAndQrCode_CommitTheAttachedEditorFirst()
      {
         _database!.User!.Settings.CleaningClipboardTimeout = 17;
         _database.User.Settings.ShowPasswordDelay = 4000;
         IAccount account = _database.User.AddService("Copy").AddAccount("A", UnitTestsHelper.Ids("a@test"), "stored");
         using AccountViewModel vm = new(account);
         FakeSecretInput input = new() { Value = "typed-copy" };
         vm.AttachPasswordInput(input);

         vm.CopyPasswordCommand.Execute(null);

         _ = account.Password.Should().Be("typed-copy");
         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal("typed-copy");
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(17));

         input.Value = "typed-qr";
         await ((AsyncRelayCommand)vm.ShowQrCodePasswordCommand).ExecuteAsync(null);

         _ = account.Password.Should().Be("typed-qr");
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().Equal(new ShowQrCodeRequest("typed-qr", 4000));
      }

      [TestMethod]
      /*
       * Without an editor (let go of), Copy and QR read nothing and use the
       * stored password; an empty one is neither copied nor shown. A disposed
       * view model keeps no editor, commits nothing, and neither copies nor
       * shows the password.
      */
      public async Task Case05_WithoutAnEditor_CopyAndQrCodeUseTheStoredPassword()
      {
         _database!.User!.Settings.ShowPasswordDelay = 4000;
         IService service = _database.User.AddService("Stored");
         IAccount account = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "stored");
         using AccountViewModel vm = new(account);
         FakeSecretInput input = new() { Value = "typed" };

         vm.AttachPasswordInput(input);
         vm.AttachPasswordInput(null);
         vm.CopyPasswordCommand.Execute(null);
         await ((AsyncRelayCommand)vm.ShowQrCodePasswordCommand).ExecuteAsync(null);

         _ = input.ReadCount.Should().Be(0);
         _ = account.Password.Should().Be("stored");
         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal("stored");
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().Equal(new ShowQrCodeRequest("stored", 4000));

         using AccountViewModel empty = new(service.AddAccount("B", UnitTestsHelper.Ids("b@test")));
         empty.CopyPasswordCommand.Execute(null);
         await ((AsyncRelayCommand)empty.ShowQrCodePasswordCommand).ExecuteAsync(null);

         _ = ViewModelTestServices.Clipboard.Texts.Should().HaveCount(1, "an empty password is not copied");
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().HaveCount(1, "nor shown");

         vm.AttachPasswordInput(input);
         vm.Dispose();
         vm.AttachPasswordInput(input);
         vm.CopyPasswordCommand.Execute(null);
         await ((AsyncRelayCommand)vm.ShowQrCodePasswordCommand).ExecuteAsync(null);

         _ = vm.CommitPendingPassword().Should().BeFalse();
         _ = vm.CommitPassword(input).Should().BeFalse();
         _ = input.ReadCount.Should().Be(0);
         _ = account.Password.Should().Be("stored");
         _ = ViewModelTestServices.Clipboard.Texts.Should().HaveCount(1, "a disposed view model copies nothing");
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().HaveCount(1, "nor shows anything");
      }

      [TestMethod]
      /*
       * An emptied editor is no new password: Core keeps the stored one, so the
       * commit changes nothing, raises nothing and gives the editor the stored
       * password back. Setting Password to empty is ignored the same way.
      */
      public void Case06_CommitPassword_EmptiedEditor_GetsTheStoredPasswordBack()
      {
         IAccount account = _database!.User!.AddService("Emptied").AddAccount("A", UnitTestsHelper.Ids("a@test"), "stored");
         using AccountViewModel vm = new(account);
         int passwordChanges = 0;
         vm.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(vm.Password))
            {
               passwordChanges++;
            }
         };
         FakeSecretInput input = new() { Value = string.Empty };

         _ = vm.CommitPassword(input).Should().BeFalse();

         _ = account.Password.Should().Be("stored");
         _ = input.Value.Should().Be("stored");
         _ = input.WriteCount.Should().Be(1);

         vm.Password = string.Empty;

         _ = account.Password.Should().Be("stored");
         _ = passwordChanges.Should().Be(0);
      }

      [TestMethod]
      /*
       * Once the session ended (the vault closed before its view did), Copy and
       * QR do nothing: without the vault's settings, the copy would never be
       * cleared and the QR code would stay until closed.
      */
      public async Task Case07_AfterTheSessionEnded_CopyAndQrCodeDoNothing()
      {
         IAccount account = _database!.User!.AddService("Ended").AddAccount("A", UnitTestsHelper.Ids("a@test"), "stored");
         using AccountViewModel vm = new(account);

         AppServices.Session.EndSession();
         vm.CopyPasswordCommand.Execute(null);
         await ((AsyncRelayCommand)vm.ShowQrCodePasswordCommand).ExecuteAsync(null);

         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty();
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * When the vault closes while Copy commits the edit in progress (an
       * auto-logout on Core's timer thread; here the session ends as the editor
       * is read), the copy keeps the clearing delay read before the commit: it
       * is still cleared.
      */
      public void Case08_Copy_KeepsTheClearingDelayWhenTheVaultClosesDuringTheCommit()
      {
         _database!.User!.Settings.CleaningClipboardTimeout = 17;
         IAccount account = _database.User.AddService("Closing").AddAccount("A", UnitTestsHelper.Ids("a@test"), "stored");
         using AccountViewModel vm = new(account);
         vm.AttachPasswordInput(new FakeSecretInput { Value = "stored", OnRead = () => AppServices.Session.EndSession() });

         vm.CopyPasswordCommand.Execute(null);

         _ = AppServices.Session.User.Should().BeNull();
         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal("stored");
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(17));
      }

      [TestMethod]
      /*
       * Likewise, when the vault closes while the QR code commits the edit in
       * progress, the QR code keeps the display delay read before the commit:
       * it still closes on its own.
      */
      public async Task Case09_QrCode_KeepsTheDisplayDelayWhenTheVaultClosesDuringTheCommit()
      {
         _database!.User!.Settings.ShowPasswordDelay = 4000;
         IAccount account = _database.User.AddService("Closing").AddAccount("A", UnitTestsHelper.Ids("a@test"), "stored");
         using AccountViewModel vm = new(account);
         vm.AttachPasswordInput(new FakeSecretInput { Value = "stored", OnRead = () => AppServices.Session.EndSession() });

         await ((AsyncRelayCommand)vm.ShowQrCodePasswordCommand).ExecuteAsync(null);

         _ = AppServices.Session.User.Should().BeNull();
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().Equal(new ShowQrCodeRequest("stored", 4000));
      }

      [TestMethod]
      /*
       * Like the password's (Case07), Copy and QR of an identifier and of an old
       * password work while the vault is open and do nothing once it is closed.
      */
      public async Task Case10_AfterTheSessionEnded_IdentifierAndOldPassword_DoNothing()
      {
         IAccount account = _database!.User!.AddService("Ended").AddAccount("A", UnitTestsHelper.Ids("a@test"), "old");
         account.Password = "new";
         using AccountViewModel vm = new(account);
         vm.LoadIdentifiers();
         vm.SelectedIdentifier = vm.Identifiers[0];
         PasswordViewModel old = vm.Passwords.Single(p => p.Password == "old");

         await copyAndShowAsync();
         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal("a@test", "old");
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().HaveCount(2);

         AppServices.Session.EndSession();
         await copyAndShowAsync();
         _ = ViewModelTestServices.Clipboard.Texts.Should().HaveCount(2);
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().HaveCount(2);

         async Task copyAndShowAsync()
         {
            vm.CopyIdentifierCommand.Execute(null);
            await ((AsyncRelayCommand)vm.ShowQrCodeIdentifierCommand).ExecuteAsync(null);
            old.CopyCommand.Execute(null);
            old.ShowQrCodeCommand.Execute(null);
         }
      }
   }
}
