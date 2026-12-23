using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// What the user selects and copies (<see cref="ClipboardPolicy.CopySelection"/>): the
   /// hosts call it in place of the system's own Copy and Cut.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class ClipboardPolicyTests
   {
      private const string TEST_USERNAME = nameof(ClipboardPolicyTests);

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
      }

      [TestCleanup]
      public void Cleanup()
      {
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
      }

      [TestMethod]
      /*
       * With no vault open (login, app settings), a selection is copied too, for a fixed
       * delay: no setting would say when to clear it.
      */
      public void Case01_NoVault_SelectionIsClearedAfterTheFixedDelay()
      {
         _ = ClipboardPolicy.CopySelection("selected").Should().BeTrue();

         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal("selected");
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter));
      }

      [TestMethod]
      [DataRow(15)]
      [DataRow(0)]
      /*
       * While a vault is open, its setting decides, zero included: that vault never
       * clears the clipboard. Once it is closed, the fixed delay is back.
      */
      public void Case02_VaultOpen_SelectionFollowsItsSetting(int cleaningClipboardTimeout)
      {
         IDatabase database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TEST_USERNAME);
         database.User!.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         AppServices.Session.StartSession(database);

         _ = ClipboardPolicy.CopySelection("selected").Should().BeTrue();

         TimeSpan? expected = cleaningClipboardTimeout > 0 ? TimeSpan.FromSeconds(cleaningClipboardTimeout) : null;
         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal("selected");
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(expected);

         AppServices.Session.EndSession();
         _ = ClipboardPolicy.CopySelection("selected").Should().BeTrue();

         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter));
      }

      [TestMethod]
      /*
       * A cut takes its text out of the field only when it was copied: nothing selected,
       * a clipboard held by another program and a host without a clipboard all say no.
      */
      public void Case03_SelectionNotCopied_IsTold()
      {
         _ = ClipboardPolicy.CopySelection(null).Should().BeFalse();
         _ = ClipboardPolicy.CopySelection(string.Empty).Should().BeFalse();

         ViewModelTestServices.Clipboard.IsHeld = true;
         _ = ClipboardPolicy.CopySelection("selected").Should().BeFalse();
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty();

         AppServices.Clipboard = null;
         _ = ClipboardPolicy.CopySelection("selected").Should().BeFalse();
      }
   }
}
