using FluentAssertions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// WPF draws a window's first frame before Loaded, so a window's zoom and fade
   /// must already be set up, on their first values, once its handle exists:
   /// started at Loaded, the finished window would show for a frame, then vanish
   /// and fade back in.
   /// </summary>
   [STATestClass]
   [DoNotParallelize]
   public sealed class WindowOpenMotionTests
   {
      private Window? _window;

      [TestCleanup]
      public void Cleanup() => _window?.Close();

      [TestMethod]
      public void AnimatedWindow_StartsItsOpeningBeforeItsFirstFrame()
      {
         _window = new Window { Content = new Border() };
         Motion.SetAnimateOpen(_window, true);

         // Creates the handle (SourceInitialized) without showing the window: no
         // frame is drawn and Loaded is not raised.
         _ = new WindowInteropHelper(_window).EnsureHandle();

         _ = _window.IsLoaded.Should().BeFalse();
         _ = VisualTreeHelper.GetChildrenCount(_window).Should().Be(1, "the template is applied before the first frame");
         FrameworkElement root = (FrameworkElement)VisualTreeHelper.GetChild(_window, 0);
         _ = root.RenderTransform.Should().BeOfType<TransformGroup>("the opening zoom is set up before the first frame, not at Loaded");
         if (Motion.Enabled)
         {
            _ = root.Opacity.Should().BeLessThan(0.05, "the first frame shows the opening's start (invisible), not the finished window");
         }
      }
   }
}
