namespace Upsilon.Apps.Passkey.GUI.MAUI.Controls
{
   /// <summary>
   /// Draws a QR code, black on white whatever the theme: many scanners do not read the reverse.
   /// </summary>
   internal sealed class QrCodeView : GraphicsView, IDrawable
   {
      // Light modules that the standard asks for around the code.
      private const int QUIET_ZONE = 4;

      public static readonly BindableProperty ModulesProperty = BindableProperty.Create(
         nameof(Modules),
         typeof(bool[][]),
         typeof(QrCodeView),
         propertyChanged: static (view, _, _) => ((QrCodeView)view).Invalidate());

      public QrCodeView() => Drawable = this;

      /// <summary>Dark modules, <c>[row][column]</c>; empty draws nothing but white.</summary>
      public bool[][]? Modules
      {
         get => (bool[][]?)GetValue(ModulesProperty);
         set => SetValue(ModulesProperty, value);
      }

      public void Draw(ICanvas canvas, RectF dirtyRect)
      {
         ArgumentNullException.ThrowIfNull(canvas);

         canvas.FillColor = Colors.White;
         canvas.FillRectangle(dirtyRect);
         if (Modules is not { Length: > 0 } modules)
         {
            return;
         }

         float side = Math.Min(dirtyRect.Width, dirtyRect.Height) / (modules.Length + (2 * QUIET_ZONE));
         float left = dirtyRect.Center.X - (modules.Length * side / 2);
         float top = dirtyRect.Center.Y - (modules.Length * side / 2);

         // One shape for all of them: filled one by one, their smoothed edges would leave a light
         // seam between two dark modules.
         using PathF dark = new();
         for (int row = 0; row < modules.Length; row++)
         {
            for (int column = 0; column < modules[row].Length; column++)
            {
               if (modules[row][column])
               {
                  dark.AppendRectangle(left + (column * side), top + (row * side), side, side);
               }
            }
         }

         canvas.FillColor = Colors.Black;
         canvas.FillPath(dark);
      }
   }
}
