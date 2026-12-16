using FluentAssertions;
using System.Windows;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using Upsilon.Apps.Passkey.GUI.WPF.Views;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// A cancelled token shows nothing. A prompt then answers Cancel: the vault
   /// window's exit prompt relies on it when the session ends while the user
   /// is asked. A view gives <c>default</c>.
   /// </summary>
   [STATestClass]
   [DoNotParallelize]
   public sealed class DialogServiceTests
   {
      [TestMethod]
      public async Task ConfirmAsync_CancelledToken_AnswersCancelWithoutShowingAWindow()
      {
         DialogService dialogs = new();

         DialogResult answer = await dialogs.ConfirmAsync(
            "Exit?",
            "Exit",
            DialogButtons.YesNoCancel,
            DialogIcon.Question,
            new CancellationToken(canceled: true));

         _ = answer.Should().Be(DialogResult.Cancel);
         _ = (Application.Current?.Windows.OfType<ThemedMessageBoxView>() ?? []).Should().BeEmpty();
      }

      [TestMethod]
      public async Task ShowAsync_CancelledToken_GivesDefaultWithoutShowingAWindow()
      {
         DialogService dialogs = new();

         bool shown = await dialogs.ShowAsync(
            new ActivitiesRequest(NeedsReview: true),
            new CancellationToken(canceled: true));

         _ = shown.Should().BeFalse();
         _ = dialogs.GetSingleton<UserActivitiesView>().Should().BeNull();
      }
   }
}
