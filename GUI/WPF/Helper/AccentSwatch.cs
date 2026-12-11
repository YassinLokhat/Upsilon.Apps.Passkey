using System.Windows;
using System.Windows.Shapes;
using Upsilon.Apps.Passkey.GUI.WPF.Themes;

namespace Upsilon.Apps.Passkey.GUI.WPF.Helper
{
   /// <summary>
   /// Fills a shape with the colour an accent choice paints in the current theme
   /// (the <c>AccentChoice.*</c> entries of the theme dictionaries) and follows
   /// theme changes: the swatches of the accent picker in User settings.
   /// </summary>
   internal static class AccentSwatch
   {
      /// <summary>The accent choice (an <c>AccentPreferences</c> code) the shape shows.</summary>
      public static readonly DependencyProperty CodeProperty = DependencyProperty.RegisterAttached(
         "Code",
         typeof(string),
         typeof(AccentSwatch),
         new PropertyMetadata(null, _onCodeChanged));

      public static string? GetCode(DependencyObject element)
      {
         ArgumentNullException.ThrowIfNull(element);
         return (string?)element.GetValue(CodeProperty);
      }

      public static void SetCode(DependencyObject element, string? value)
      {
         ArgumentNullException.ThrowIfNull(element);
         element.SetValue(CodeProperty, value);
      }

      private static void _onCodeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
      {
         if (d is not Shape shape)
         {
            return;
         }

         if (e.NewValue is string { Length: > 0 } code)
         {
            // A resource reference, like {DynamicResource}: the swatch repaints
            // when the theme dictionary is swapped.
            shape.SetResourceReference(Shape.FillProperty, ThemeService.AccentChoiceKey(code));
         }
         else
         {
            shape.ClearValue(Shape.FillProperty);
         }
      }
   }
}
