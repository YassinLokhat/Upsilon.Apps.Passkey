using System.Xml.Linq;
using FluentAssertions;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Each host has its own colour dictionaries, since neither can read the other's: they are read
   /// here as plain files, which the project embeds.
   /// </summary>
   [TestClass]
   public sealed class StrataColorsTests
   {
      private static readonly XName _key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
      private static readonly XName _mauiKey = XName.Get("Key", "http://schemas.microsoft.com/winfx/2009/xaml");

      // The close button of the title bar and the glows: no MAUI view has them.
      private static readonly string[] _wpfOnly =
      [
         "ChromeCloseForegroundBrush",
         "ChromeCloseHoverBrush",
         "ChromeClosePressedBrush",
         "CoreGlowOpacity",
         "Glow.SoftColor",
         "Glow.SoftStrength",
         "Glow.WarningColor",
         "Glow.WarningStrength",
      ];

      [TestMethod]
      [DataRow("Dark")]
      [DataRow("Light")]
      /*
       * Both hosts paint a theme with the same colours: one that is added, removed
       * or changed in a host has to be in the other.
      */
      public void Case01_BothHosts_HaveTheSameColours(string theme)
      {
         Dictionary<string, string> wpf = _read($"Wpf.{theme}.xaml", _key);
         Dictionary<string, string> maui = _read($"Maui.{theme}.xaml", _mauiKey);

         _ = wpf.Keys.Should().Contain(_wpfOnly);
         _ = maui.Should().BeEquivalentTo(wpf.Where(static color => !_wpfOnly.Contains(color.Key)));
      }

      // A colour is in an attribute of its brush, or is the text of the element.
      private static Dictionary<string, string> _read(string resource, XName key)
      {
         using Stream file = typeof(StrataColorsTests).Assembly.GetManifestResourceStream(resource)!;
         return XDocument.Load(file).Root!.Elements()
            .Where(element => element.Attribute(key) is not null)
            .ToDictionary(
               element => element.Attribute(key)!.Value,
               static element => (element.Attribute("Color")?.Value ?? element.Value).ToUpperInvariant());
      }
   }
}
