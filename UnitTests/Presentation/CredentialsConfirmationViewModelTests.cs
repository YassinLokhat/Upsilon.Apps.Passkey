using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class CredentialsConfirmationViewModelTests
   {
      [TestMethod]
      public void ValidateCredentials_AcceptsFullSequenceInOrder()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one", "two"], isNew: true);

         vm.ValidateCredentials("alice").Should().BeFalse();
         vm.IsAwaitingPasskeys.Should().BeTrue();
         vm.ValidateCredentials("one").Should().BeFalse();
         vm.ValidateCredentials("two").Should().BeTrue();
      }

      [TestMethod]
      public void ValidateCredentials_MistypePoisonsSequenceUntilClear_LikeLogin()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: false);

         // Intentional: a mistype poisons the sequence until Escape (login parity — not a bug).
         vm.ValidateCredentials("bob").Should().BeFalse();
         vm.IsAwaitingPasskeys.Should().BeTrue();

         // Later correct factors cannot recover a poisoned sequence (deliberate no-rollback).
         vm.ValidateCredentials("one").Should().BeFalse();

         vm.ClearCredentials();
         vm.IsAwaitingPasskeys.Should().BeFalse();
         vm.ValidateCredentials("alice").Should().BeFalse();
         vm.ValidateCredentials("one").Should().BeTrue();
      }

      [TestMethod]
      public void ClearCredentials_ResetsToUsernameStep()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: true);

         _ = vm.ValidateCredentials("alice");
         vm.IsAwaitingPasskeys.Should().BeTrue();

         vm.ClearCredentials();
         vm.IsAwaitingPasskeys.Should().BeFalse();
         vm.ValidateCredentials("alice").Should().BeFalse();
         vm.ValidateCredentials("one").Should().BeTrue();
      }

      [TestMethod]
      public void ReleaseExpectedCredentials_RejectsFurtherValidation()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: false);

         vm.ReleaseExpectedCredentials();
         vm.ValidateCredentials("alice").Should().BeFalse();
         vm.ValidateCredentials("one").Should().BeFalse();
      }
      [TestMethod]
      public void ValidateCredentials_RejectsPastEndEmptyAndNonOrdinalMatches()
      {
         CredentialsConfirmationViewModel vm = new(["Élise", "ß"], isNew: true);

         vm.ValidateCredentials("ÉLISE").Should().BeFalse();
         vm.ClearCredentials();
         vm.ValidateCredentials("").Should().BeFalse();
         vm.ClearCredentials();
         vm.ValidateCredentials(null).Should().BeFalse();
         vm.ClearCredentials();
         vm.ValidateCredentials("Élise").Should().BeFalse();
         vm.ValidateCredentials("ss").Should().BeFalse();
         vm.ClearCredentials();
         vm.ValidateCredentials("Élise").Should().BeFalse();
         vm.ValidateCredentials("ß").Should().BeTrue();
         vm.ValidateCredentials("ß").Should().BeFalse();
      }

      [TestMethod]
      public void SubmitUsername_IgnoresBlank_AndTakesARightOrWrongNameAlike()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: false);

         vm.SubmitUsername(null).Should().Be(CredentialEntryStep.Ignored);
         vm.SubmitUsername(" \t ").Should().Be(CredentialEntryStep.Ignored);
         vm.IsAwaitingPasskeys.Should().BeFalse("blank input is not a factor");

         // No hint about which factor was wrong: the prompt moves on either way.
         vm.SubmitUsername("bob").Should().Be(CredentialEntryStep.Next);
         vm.IsAwaitingPasskeys.Should().BeTrue();
         vm.ClearCredentials();
         vm.SubmitUsername("alice").Should().Be(CredentialEntryStep.Next);
         vm.IsAwaitingPasskeys.Should().BeTrue();
      }

      [TestMethod]
      public void SubmitPasskey_ReadsOnce_ClearsBeforeValidating_AndCompletesOnTheLastFactor()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one", "two"], isNew: false);
         FakeSecretInput input = new();
         int clearsWhenCompleted = -1;
         vm.CloseRequested += (s, e) => clearsWhenCompleted = input.ClearCount;
         vm.SubmitUsername("alice").Should().Be(CredentialEntryStep.Next);

         input.Value = "one";
         vm.SubmitPasskey(input).Should().Be(CredentialEntryStep.Next);
         input.ReadCount.Should().Be(1);
         input.ClearCount.Should().Be(1);
         input.Value.Should().BeEmpty();

         input.Value = "two";
         vm.SubmitPasskey(input).Should().Be(CredentialEntryStep.Completed);
         input.ReadCount.Should().Be(2);
         clearsWhenCompleted.Should().Be(2, "the input is cleared before the factor is checked");
         vm.Result.Should().BeTrue();

         // Completion is final: the input is no longer read or cleared.
         input.Value = "two";
         vm.SubmitPasskey(input).Should().Be(CredentialEntryStep.Ignored);
         vm.SubmitUsername("alice").Should().Be(CredentialEntryStep.Ignored);
         input.ReadCount.Should().Be(2);
         input.ClearCount.Should().Be(2);
         input.Value.Should().Be("two");
         input.WriteCount.Should().Be(0, "the prompt never writes a secret back");
      }

      [TestMethod]
      public void SubmitPasskey_EmptyIsIgnoredWithoutClearing_AndAWrongFactorIsNext()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: true);
         FakeSecretInput input = new();
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;
         _ = vm.SubmitUsername("alice");

         vm.SubmitPasskey(input).Should().Be(CredentialEntryStep.Ignored);
         input.ReadCount.Should().Be(1);
         input.ClearCount.Should().Be(0);

         input.Value = "wrong";
         vm.SubmitPasskey(input).Should().Be(CredentialEntryStep.Next);
         input.ClearCount.Should().Be(1);
         input.Value.Should().BeEmpty();

         // Poisoned until Escape: even the right passkey only moves on.
         input.Value = "one";
         vm.SubmitPasskey(input).Should().Be(CredentialEntryStep.Next);
         input.Value.Should().BeEmpty();
         vm.Result.Should().BeFalse();
         closes.Should().Be(0);

         FluentActions.Invoking(() => vm.SubmitPasskey(null!)).Should().Throw<ArgumentNullException>();
      }
   }
}