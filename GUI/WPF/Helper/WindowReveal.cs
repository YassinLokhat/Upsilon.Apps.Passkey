using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Upsilon.Apps.Passkey.GUI.WPF.Helper
{
   /// <summary>
   /// Clears the surface under a window's content to the window's background
   /// colour (not white) before its first frame, and again whenever that colour
   /// changes, so opening a window and the zoom and fade of its content
   /// (<see cref="Motion.Open"/>) never flash another colour, in either theme.
   /// </summary>
   internal static class WindowReveal
   {
      private static readonly DependencyPropertyDescriptor _background =
         DependencyPropertyDescriptor.FromProperty(Control.BackgroundProperty, typeof(Window));

      /// <summary>Call on SourceInitialized (handle created, not yet shown).</summary>
      public static void Prepare(Window window)
      {
         ArgumentNullException.ThrowIfNull(window);

         IntPtr handle = new WindowInteropHelper(window).Handle;
         if (handle == IntPtr.Zero || HwndSource.FromHwnd(handle) is not HwndSource source)
         {
            return;
         }

         _clearToBackground(window, source);
         EventHandler onBackground = (_, _) => _clearToBackground(window, source);
         _background.AddValueChanged(window, onBackground);
         window.Closed += (_, _) => _background.RemoveValueChanged(window, onBackground);
      }

      private static void _clearToBackground(Window window, HwndSource source)
      {
         if (source.CompositionTarget is HwndTarget target && window.Background is SolidColorBrush { Color: var color })
         {
            target.BackgroundColor = color;
         }
      }
   }
}
