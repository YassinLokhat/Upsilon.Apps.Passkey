using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The gate before the user settings: who gets a <see cref="UserSettingsAccess"/>, and what
   /// it is still worth once the vault closes or another one opens.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class UserSettingsAccessTests
   {
      private const string TEST_USERNAME = nameof(UserSettingsAccessTests);
      private const string OTHER_USERNAME = TEST_USERNAME + "Other";

      private IDatabase? _database;

      private static FakeDialogService _dialogs => ViewModelTestServices.Dialogs;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         UnitTestsHelper.ClearTestEnvironment(OTHER_USERNAME);
         _database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TEST_USERNAME);
         AppServices.Session.StartSession(_database);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _database?.Close();
         _database = null;
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         UnitTestsHelper.ClearTestEnvironment(OTHER_USERNAME);
      }

      [TestMethod]
      /*
       * Without a session, the settings are those of a new user: nothing is asked.
       */
      public async Task Case01_NewUser_AsksNothing()
      {
         AppServices.Session.EndSession();

         UserSettingsAccess? access = await UserSettingsAccess.RequestAsync();

         _ = access.Should().NotBeNull();
         _ = access!.Database.Should().BeNull();
         _ = _dialogs.ShownRequests.Should().BeEmpty();
         _ = (await access.ConfirmAsync()).Should().BeFalse("a new user has no stored credentials to confirm");
         _ = _dialogs.ShownRequests.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * With a vault open, its username and every passkey are asked again, then wiped from the
       * request: the access is for that vault.
       */
      public async Task Case02_OpenVault_AsksItsCredentials_ThenWipesThem()
      {
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _dialogs.Showing = request =>
         {
            ConfirmCredentialsRequest confirm = (ConfirmCredentialsRequest)request;
            _ = confirm.IsNew.Should().BeFalse();
            _ = confirm.Credentials.Should().Equal([TEST_USERNAME, .. _database!.User!.Passkeys]).And.HaveCount(3);
         };

         UserSettingsAccess? access = await UserSettingsAccess.RequestAsync();

         _ = access.Should().NotBeNull();
         _ = access!.Database.Should().BeSameAs(_database);
         _ = _dialogs.ShownRequests.Should().ContainSingle().Which.Should().BeOfType<ConfirmCredentialsRequest>()
            .Which.Credentials.Should().OnlyContain(static c => c == null, "the stored credentials are wiped once answered");
      }

      [TestMethod]
      /*
       * Wrong credentials never complete the prompt: the user gives up, and gets no access.
       */
      public async Task Case03_GivenUp_GivesNothing()
      {
         _ = (await UserSettingsAccess.RequestAsync()).Should().BeNull();
         _ = _dialogs.ShownRequests.Should().ContainSingle()
            .Which.Should().BeOfType<ConfirmCredentialsRequest>()
            .Which.Credentials.Should().OnlyContain(static c => c == null);
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The prompt can outlive the session: once the vault is closed (auto-logout), or is no
       * longer the session's although still open, the right credentials give no access.
       */
      public async Task Case04_VaultClosedOrMovedMeanwhile_GivesNothing(bool vaultStaysOpen)
      {
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _dialogs.Showing = _ =>
         {
            if (vaultStaysOpen)
            {
               AppServices.Session.EndSession(closeDatabase: false);
            }
            else
            {
               _database!.Close();
            }
         };

         _ = (await UserSettingsAccess.RequestAsync()).Should().BeNull();
         _ = _dialogs.ShownRequests.Should().ContainSingle();
      }

      [TestMethod]
      /*
       * Auto-logout closes the vault before the host ends the session: nothing is asked about a
       * closed vault, and its settings do not open as a new user's.
       */
      public async Task Case05_VaultClosedBeforeTheSessionEnds_GivesNothing()
      {
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _database!.Close();

         _ = (await UserSettingsAccess.RequestAsync()).Should().BeNull();
         _ = _dialogs.ShownRequests.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * One access opens the settings once: a host that kept it cannot open them again without
       * the question.
       */
      public void Case06_UsedTwice_Throws()
      {
         UserSettingsAccess access = ViewModelTestServices.GetSettingsAccess();
         using (UserSettingsViewModel settings = new(access))
         {
            _ = settings.Username.Should().Be(TEST_USERNAME);
         }

         Func<UserSettingsViewModel> again = () => new UserSettingsViewModel(access);
         _ = again.Should().Throw<InvalidOperationException>();
      }

      [TestMethod]
      /*
       * What the settings ask again before a deletion or new credentials is about their own
       * vault: right answers are worth nothing once another vault is the session's.
       */
      public async Task Case07_Confirm_OnceAnotherVaultIsOpen_IsRefused()
      {
         UserSettingsAccess access = ViewModelTestServices.GetSettingsAccess();
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;
         _ = (await access.ConfirmAsync()).Should().BeTrue();

         IDatabase other = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), OTHER_USERNAME);
         AppServices.Session.EndSession(closeDatabase: false);
         AppServices.Session.StartSession(other);

         _ = (await access.ConfirmAsync()).Should().BeFalse();

         _database!.Close();
         _ = (await access.ConfirmAsync()).Should().BeFalse();
         _ = _dialogs.ShownRequests.Should().HaveCount(2, "nothing is asked about a closed vault");
      }
   }
}
