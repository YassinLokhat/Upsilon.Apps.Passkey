using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Exit prompt of the vault window while the offline leak filter update
   /// runs: a session that ends meanwhile must win over the answer, or the
   /// vault window stays open without a session.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class VaultExitPromptTests
   {
      private const string TestUsername = nameof(VaultExitPromptTests);

      private IDatabase? _database;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();

         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         _database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TestUsername);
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
      public async Task Case01_IdleUpdate_ExitsWithoutPrompt()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;

         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => false);

         _ = decision.Should().Be(VaultExitDecision.Exit);
         _ = dialogs.ConfirmCount.Should().Be(0);
      }

      [TestMethod]
      public async Task Case02_BusyUpdate_YesExitsAndLetsTheUpdateFinish()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Yes;

         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => true);

         _ = decision.Should().Be(VaultExitDecision.ExitContinueUpdate);
         _ = dialogs.ConfirmCount.Should().Be(1);
         _ = dialogs.LastConfirmToken.CanBeCanceled.Should().BeTrue("the prompt must close when the session ends");
         _ = dialogs.LastConfirmToken.IsCancellationRequested.Should().BeFalse();
      }

      [TestMethod]
      public async Task Case03_BusyUpdate_NoExitsAndCancelsTheUpdate()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.No;

         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => true);

         _ = decision.Should().Be(VaultExitDecision.ExitCancelUpdate);
      }

      [TestMethod]
      public async Task Case04_BusyUpdate_CancelStays()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Cancel;

         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => true);

         _ = decision.Should().Be(VaultExitDecision.Stay);
         _ = _database!.User.Should().NotBeNull();
      }

      [TestMethod]
      public async Task Case05_SessionEndsWhilePrompted_EndsWhateverTheAnswer()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.Confirming = () => _database!.Close();

         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => true);

         _ = decision.Should().Be(VaultExitDecision.SessionEnded);
         _ = dialogs.LastConfirmToken.IsCancellationRequested.Should().BeTrue("the database closing cancels the prompt");
      }

      [TestMethod]
      public async Task Case06_SessionEndsWhilePrompted_CancelAlsoEnds()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Cancel;
         dialogs.Confirming = () => _database!.Close();

         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => true);

         _ = decision.Should().Be(VaultExitDecision.SessionEnded, "staying would leave the vault window open without a session");
      }

      [TestMethod]
      public async Task Case07_UpdateFinishesWhilePrompted_Exits()
      {
         bool busy = true;
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.No;
         dialogs.Confirming = () => busy = false;

         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => busy);

         _ = decision.Should().Be(VaultExitDecision.Exit, "no update is left to cancel");
      }

      [TestMethod]
      public async Task Case08_SessionAlreadyEnded_EndsWithoutPrompt()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         AppServices.Session.EndSession();

         VaultExitDecision closed = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => true);
         VaultExitDecision none = await VaultExitPrompt.ConfirmExitAsync(null, dialogs, () => true);

         _ = closed.Should().Be(VaultExitDecision.SessionEnded);
         _ = none.Should().Be(VaultExitDecision.SessionEnded);
         _ = dialogs.ConfirmCount.Should().Be(0);
      }

      [TestMethod]
      public async Task Case09_PromptOver_ClosingLaterDoesNotReachIt()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Cancel;

         _ = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () => true);

         Action close = () => _database!.Close();
         _ = close.Should().NotThrow();
         _ = dialogs.LastConfirmToken.IsCancellationRequested.Should().BeFalse("the prompt unsubscribed once answered");
      }

      [TestMethod]
      public async Task Case10_SessionEndsBeforeThePromptListens_EndsWithoutPrompt()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;

         // The session ends after the first check and before the prompt
         // listens for the close, as an auto-logout on the timer thread can.
         VaultExitDecision decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, () =>
         {
            AppServices.Session.EndSession();
            return true;
         });

         _ = decision.Should().Be(VaultExitDecision.SessionEnded);
         _ = dialogs.ConfirmCount.Should().Be(0);
      }
   }
}
