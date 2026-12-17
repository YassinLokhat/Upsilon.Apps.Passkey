using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class ToolViewModelsTests
   {
      [TestCleanup]
      public void Cleanup() => AppServices.Reset();

      [TestMethod]
      public void QrCode_ExpiresOnce_ClearsMatrix_AndIgnoresLateTicks()
      {
         FakeTimerFactory timers = new();
         QrCodeViewModel vm = new("secret", 1500, timers);
         int expired = 0;
         vm.CloseRequested += (s, e) => expired++;

         vm.Modules.Should().NotBeEmpty();
         timers.Last!.Interval.Should().Be(TimeSpan.FromMilliseconds(1500));
         timers.Last.IsRunning.Should().BeTrue();

         timers.Last.Fire();
         timers.Last.Fire();

         expired.Should().Be(1);
         vm.Modules.Should().BeEmpty();
         vm.IsClosed.Should().BeTrue();
         timers.Last.IsRunning.Should().BeFalse();
         timers.Last.IsDisposed.Should().BeTrue();
      }

      [TestMethod]
      public void QrCode_EarlyClose_StopsTimer_AndNeverRaisesExpired()
      {
         FakeTimerFactory timers = new();
         QrCodeViewModel vm = new("secret", 1000, timers);
         bool expired = false;
         vm.CloseRequested += (s, e) => expired = true;

         vm.Close();
         timers.Last!.Fire();

         expired.Should().BeFalse();
         timers.Last.IsRunning.Should().BeFalse();
         vm.Modules.Should().BeEmpty();
      }

      [TestMethod]
      [DataRow(0)]
      [DataRow(-5)]
      public void QrCode_NonPositiveDelay_CreatesNoTimer(int delay)
      {
         FakeTimerFactory timers = new();
         QrCodeViewModel vm = new("secret", delay, timers);

         timers.Last.Should().BeNull();
         vm.Modules.Should().NotBeEmpty();
      }

      [TestMethod]
      public void InsertIdentifier_OrdersPrefixFirst_FiltersByType_AndTrims()
      {
         IIdentifier[] known =
         [
            new Identifier(IdentifierType.Email, "bob@alice.io"),
            new Identifier(IdentifierType.Username, "alice"),
            new Identifier(IdentifierType.Email, "alice@x.io"),
         ];
         InsertIdentifierViewModel vm = new(known, null)
         {
            Type = InsertIdentifierViewModel.AllIdentifierType,
            Identifier = "ALI",
         };

         vm.Identifiers.Should().Equal("alice", "alice@x.io", "bob@alice.io");

         vm.Type = IdentifierType.Email;
         vm.Identifiers.Should().Equal("alice@x.io", "bob@alice.io");

         vm.Identifier = "  new  ";
         vm.ToIdentifier().Value.Should().Be("new");
         vm.ToIdentifier().Type.Should().Be(IdentifierType.Email);
      }

      [TestMethod]
      public void InsertIdentifier_StartsOnTheIdentifierType_OrOnAll()
      {
         InsertIdentifierViewModel none = new([], null);
         none.Type.Should().Be(InsertIdentifierViewModel.AllIdentifierType);
         none.SelectedTypeChoice.Should().BeSameAs(none.TypeChoices[0]);

         new InsertIdentifierViewModel([], new Identifier((IdentifierType)200, "x")).Type
            .Should().Be(InsertIdentifierViewModel.AllIdentifierType, "an unknown type is not a choice");

         InsertIdentifierViewModel vm = new([], new Identifier(IdentifierType.Email, "a@x.io"));
         vm.Type.Should().Be(IdentifierType.Email);
         vm.SelectedTypeChoice.Type.Should().Be(IdentifierType.Email);

         List<string?> changed = [];
         vm.PropertyChanged += (s, e) => changed.Add(e.PropertyName);
         vm.SelectedTypeChoice = vm.TypeChoices.First(c => c.Type == IdentifierType.PhoneNumber);
         vm.Type.Should().Be(IdentifierType.PhoneNumber);
         changed.Should().Contain([nameof(vm.Type), nameof(vm.SelectedTypeChoice)]);

         vm.SelectedTypeChoice = null!;
         vm.Type.Should().Be(IdentifierType.PhoneNumber, "a picker that loses its selection changes nothing");
      }

      [TestMethod]
      public void InsertIdentifier_WithAll_TakesTheKnownOrDetectedType_NeverAll()
      {
         IIdentifier[] known =
         [
            new Identifier(IdentifierType.Username, "bob@x.io"),
            new Identifier(InsertIdentifierViewModel.AllIdentifierType, "+33600000000"),
         ];
         InsertIdentifierViewModel vm = new(known, null) { Identifier = "  bob@x.io  " };

         vm.ToIdentifier().Should().Be(new Identifier(IdentifierType.Username, "bob@x.io"), "a known identifier keeps its type");

         vm.Identifier = "carol@x.io";
         vm.ToIdentifier().Type.Should().Be(IdentifierType.Email);

         vm.Identifier = "+33600000000";
         vm.ToIdentifier().Type.Should().Be(IdentifierType.PhoneNumber, "a value stored as All takes the detected type");

         vm.Identifier = "BOB@X.IO";
         vm.ToIdentifier().Type.Should().Be(IdentifierType.Email, "a known value matches with the same case only");
      }

      [TestMethod]
      public void PasswordGenerator_Close_ClearsSecret_AndDropsLateResults()
      {
         PasswordGeneratorViewModel vm = new() { CheckIfLeaked = false };
         vm.GeneratedPassword = "typed-secret";

         vm.Close();
         vm.GeneratedPassword.Should().BeEmpty();

         vm.PasswordLength = 30;
         vm.GeneratedPassword.Should().BeEmpty();
      }
   }
}
