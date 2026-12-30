using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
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

      /// <summary>The only question asked.</summary>
      private static CredentialsConfirmationViewModel _question
         => _dialogs.ShownRequests.Should().ContainSingle().Which.Should().BeOfType<ConfirmCredentialsRequest>().Which.ViewModel;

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
       * With a vault open, its username and its passkeys are asked again: the access is for
       * that vault.
       */
      public async Task Case02_OpenVault_AsksItsCredentials()
      {
         _dialogs.KnowCredentials();

         UserSettingsAccess? access = await UserSettingsAccess.RequestAsync();

         _ = access.Should().NotBeNull();
         _ = access!.Database.Should().BeSameAs(_database);
         _ = _question.IsNew.Should().BeFalse();
      }

      [TestMethod]
      [DataRow(0)]
      [DataRow(1)]
      [DataRow(2)]
      /*
       * The user gives up before the last passkey, whatever they typed: no access. The question
       * keeps nothing of the credentials: the right ones, typed afterwards, match nothing.
       */
      public async Task Case03_GivenUp_GivesNothing(int typedCount)
      {
         string[] credentials = [TEST_USERNAME, .. _database!.User!.Passkeys];
         _ = credentials.Should().HaveCount(3);
         _dialogs.Showing = request => _type(((ConfirmCredentialsRequest)request).ViewModel, credentials[..typedCount]);

         _ = (await UserSettingsAccess.RequestAsync()).Should().BeNull();

         _type(_question, credentials);
         _ = _question.Result.Should().BeFalse();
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
         _dialogs.KnowCredentials();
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
         _ = _question.Result.Should().BeTrue();
      }

      [TestMethod]
      /*
       * Auto-logout closes the vault before the host ends the session: nothing is asked about a
       * closed vault, and its settings do not open as a new user's.
       */
      public async Task Case05_VaultClosedBeforeTheSessionEnds_GivesNothing()
      {
         _dialogs.KnowCredentials();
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
         _dialogs.KnowCredentials();
         _ = (await access.ConfirmAsync()).Should().BeTrue();

         IDatabase other = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), OTHER_USERNAME);
         AppServices.Session.EndSession(closeDatabase: false);
         AppServices.Session.StartSession(other);

         _ = (await access.ConfirmAsync()).Should().BeFalse();

         _database!.Close();
         _ = (await access.ConfirmAsync()).Should().BeFalse();
         _ = _dialogs.ShownRequests.Should().HaveCount(2, "nothing is asked about a closed vault");
      }

      [TestMethod]
      /*
       * A host that has no view for the question, or that answers it by itself, gives no access:
       * only what the user typed counts.
       */
      public async Task Case08_HostAnsweringByItself_GivesNothing()
      {
         _dialogs.ViewResults[typeof(ConfirmCredentialsRequest)] = true;

         _ = (await UserSettingsAccess.RequestAsync()).Should().BeNull();
         _ = _question.Result.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The host leaves the question up once the vault closed: nobody waits for it, and the
       * right credentials, typed too late, match nothing.
       */
      public async Task Case09_QuestionLeftUp_IsGivenUpWithTheVault()
      {
         string[] credentials = [TEST_USERNAME, .. _database!.User!.Passkeys];
         _dialogs.LeavesViewsOpen = true;
         Task<UserSettingsAccess?> asking = UserSettingsAccess.RequestAsync();
         _ = asking.IsCompleted.Should().BeFalse();

         _database.Close();

         _ = (await asking.WaitAsync(TimeSpan.FromSeconds(30))).Should().BeNull();
         _type(_question, credentials);
         _ = _question.Result.Should().BeFalse();
      }

      private static void _type(CredentialsConfirmationViewModel question, IEnumerable<string> credentials)
      {
         foreach (string credential in credentials)
         {
            _ = question.ValidateCredentials(credential);
         }
      }
   }
}
