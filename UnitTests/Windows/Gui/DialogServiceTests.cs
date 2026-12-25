using FluentAssertions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using Upsilon.Apps.Passkey.GUI.WPF.Views;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// A cancelled token shows nothing. A prompt then answers Cancel: the vault
   /// window's exit prompt relies on it when the session ends while the user
   /// is asked. A view gives <c>default</c>. A modal leaves the keyboard focus to
   /// the window behind it.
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

      [TestMethod]
      /*
       * The button that opens a modal is disabled while its command runs. Its
       * window has the keyboard focus once the modal closes: the shortcuts are
       * heard, and an Enter still held down does not press the button again.
      */
      public void ShowDialog_FromAButtonDisabledMeanwhile_LeavesTheFocusToItsWindow()
      {
         DialogService dialogs = new();
         Button button = new();
         Window window = _offScreen(new Window { Content = button });
         Window modal = _offScreen(new Window());
         modal.Loaded += (_, _) => _ = modal.Dispatcher.BeginInvoke(modal.Close);

         try
         {
            window.Show();
            _ = button.Focus();
            _ = Keyboard.FocusedElement.Should().BeSameAs(button);

            button.IsEnabled = false;
            _ = dialogs.ShowDialog(modal);
            button.IsEnabled = true;

            _ = Keyboard.FocusedElement.Should().BeSameAs(window);
         }
         finally
         {
            window.Close();
         }
      }

      private static Window _offScreen(Window window)
      {
         window.Width = 160;
         window.Height = 90;
         window.WindowStartupLocation = WindowStartupLocation.Manual;
         window.Left = -10000;
         window.Top = -10000;
         window.ShowInTaskbar = false;
         return window;
      }
   }
}
