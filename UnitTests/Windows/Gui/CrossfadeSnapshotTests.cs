using FluentAssertions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// The theme crossfade lays a bitmap of a window's frame exactly over that
   /// frame. The bitmap must hold the frame from its own top-left corner to its
   /// bottom-right one, wherever the frame sits in its parent (a maximized
   /// window's frame sits 7 px in), or the old colours seem to jump.
   /// </summary>
   [STATestClass]
   public sealed class CrossfadeSnapshotTests
   {
      [TestMethod]
      public void Render_ElementAtTheOrigin_FillsTheBitmap() => _checkCorners(0);

      [TestMethod]
      public void Render_OffsetElement_FillsTheBitmapWithoutShift() => _checkCorners(7);

      private static void _checkCorners(double offset)
      {
         Border frame = new()
         {
            Width = 40,
            Height = 30,
            Margin = new Thickness(offset),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Red,
         };
         Grid parent = new() { Background = Brushes.Blue, UseLayoutRounding = true, Children = { frame } };
         parent.Measure(new Size(100, 100));
         parent.Arrange(new Rect(0, 0, 100, 100));

         BitmapSource bitmap = ContentTransition.Render(frame);

         // One pixel in from each corner: the edges may be blended at some scales.
         _ = _pixel(bitmap, 1, 1).Should().Be(Colors.Red, "the bitmap starts at the frame's own top-left corner");
         _ = _pixel(bitmap, bitmap.PixelWidth - 2, bitmap.PixelHeight - 2).Should().Be(Colors.Red, "and ends at its bottom-right corner, nothing cut off");
      }

      private static Color _pixel(BitmapSource bitmap, int x, int y)
      {
         byte[] bgra = new byte[4];
         bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), bgra, 4, 0);
         return Color.FromArgb(bgra[3], bgra[2], bgra[1], bgra[0]);
      }
   }
}
