using System.Globalization;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Localization
{
   /// <summary>
   /// <c>{loc:Loc Button_Save}</c>: a text of the shared catalog, read again when the language
   /// changes. Access keys, WPF's, are left out.
   /// </summary>
   [AcceptEmptyServiceProvider]
   [ContentProperty(nameof(Key))]
   internal sealed class LocExtension : IMarkupExtension<BindingBase>
   {
      private static readonly StripConverter _strip = new();

      /// <summary>Name of the text in <c>Strings.resx</c>.</summary>
      public string Key { get; set; } = string.Empty;

      public BindingBase ProvideValue(IServiceProvider serviceProvider)
         => new Binding($"[{Key}]", BindingMode.OneWay, _strip, source: LocalizationCatalog.Instance);

      object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);

      private sealed class StripConverter : IValueConverter
      {
         public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
            => value is string text ? AccessKeyText.Strip(text) : value;

         public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
      }
   }
}
