using FluentAssertions;
using System.Windows;
using System.Windows.Media;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.WPF.Themes;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   [TestClass]
   [DoNotParallelize]
   public sealed class ThemeServiceTests
   {
      [TestInitialize]
      public void Initialize()
      {
         ThemeService.DetectSystemLightTheme = static () => false;
         _ = ThemeService.Apply(ThemeService.DarkCode);
      }

      [TestCleanup]
      public void Cleanup()
      {
         ThemeService.DetectSystemLightTheme = static () => false;
         _ = ThemeService.Apply(ThemeService.DarkCode, AccentPreferences.DefaultCode);
         ThemeService.Shutdown();
      }

      [TestMethod]
      public void GetThemeOrDefault_FallsBackToSystem()
      {
         _ = ThemeService.GetThemeOrDefault(null).Should().Be(ThemeService.SystemCode);
         _ = ThemeService.GetThemeOrDefault(string.Empty).Should().Be(ThemeService.SystemCode);
         _ = ThemeService.GetThemeOrDefault("not-a-theme").Should().Be(ThemeService.SystemCode);
         _ = ThemeService.GetThemeOrDefault("light").Should().Be(ThemeService.LightCode);
         _ = ThemeService.GetThemeOrDefault(" Dark ").Should().Be(ThemeService.DarkCode, "the session reads it as Dark too");
      }

      [TestMethod]
      public void ResolveAppearance_SystemFollowsOsSeam()
      {
         ThemeService.DetectSystemLightTheme = static () => true;
         _ = ThemeService.ResolveAppearance(ThemeService.SystemCode).Should().Be(ThemeService.LightCode);

         ThemeService.DetectSystemLightTheme = static () => false;
         _ = ThemeService.ResolveAppearance(ThemeService.SystemCode).Should().Be(ThemeService.DarkCode);

         _ = ThemeService.ResolveAppearance(ThemeService.LightCode).Should().Be(ThemeService.LightCode);
         _ = ThemeService.ResolveAppearance(ThemeService.DarkCode).Should().Be(ThemeService.DarkCode);
      }

      [TestMethod]
      public void Apply_EmptyOrUnknownPreference_FollowsWindows()
      {
         // No vault open, or a vault without a theme of its own.
         ThemeService.DetectSystemLightTheme = static () => true;

         _ = ThemeService.Apply(string.Empty).Should().BeTrue();
         _ = ThemeService.CurrentPreference.Should().Be(ThemeService.SystemCode);
         _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.LightCode);
         _ = ThemeService.IsDarkAppearance.Should().BeFalse();

         _ = ThemeService.Apply("not-a-theme").Should().BeFalse("it is still Windows' theme");
         _ = ThemeService.Apply(null).Should().BeFalse();
         _ = ThemeService.CurrentPreference.Should().Be(ThemeService.SystemCode);
      }

      [TestMethod]
      public void Apply_SystemPreferenceUsesOsSeam()
      {
         ThemeService.DetectSystemLightTheme = static () => true;
         _ = ThemeService.Apply(ThemeService.SystemCode).Should().BeTrue();
         _ = ThemeService.CurrentPreference.Should().Be(ThemeService.SystemCode);
         _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.LightCode);
      }

      [TestMethod]
      public void Apply_KeepsKnownAccents_AndFallsBackToTheDefault()
      {
         _ = ThemeService.CurrentAccent.Should().Be(AccentPreferences.DefaultCode);

         _ = ThemeService.Apply(ThemeService.DarkCode, "violet");
         _ = ThemeService.CurrentAccent.Should().Be(AccentPreferences.VioletCode);

         _ = ThemeService.Apply(ThemeService.DarkCode, "not-an-accent");
         _ = ThemeService.CurrentAccent.Should().Be(AccentPreferences.DefaultCode);

         // The theme itself is left as it was.
         _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.DarkCode);

         // A theme alone keeps the accent painted.
         _ = ThemeService.Apply(ThemeService.DarkCode, AccentPreferences.PinkCode);
         _ = ThemeService.Apply(ThemeService.LightCode);
         _ = ThemeService.CurrentAccent.Should().Be(AccentPreferences.PinkCode);
      }

      [TestMethod]
      /*
       * A theme and an accent that change together are painted in one pass:
       * one dictionary swap and one crossfade, so one ThemeChanged.
      */
      public void Apply_ThemeAndAccentTogether_PaintOnce()
      {
         int painted = 0;
         void count(object? sender, EventArgs e) => painted++;
         ThemeService.ThemeChanged += count;

         try
         {
            _ = ThemeService.Apply(ThemeService.LightCode, AccentPreferences.PinkCode).Should().BeTrue();
            _ = painted.Should().Be(1);
            _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.LightCode);
            _ = ThemeService.CurrentAccent.Should().Be(AccentPreferences.PinkCode);

            _ = ThemeService.Apply(ThemeService.LightCode, AccentPreferences.PinkCode).Should().BeFalse();
            _ = painted.Should().Be(1, "nothing changed");

            _ = ThemeService.Apply(ThemeService.LightCode, AccentPreferences.SkyCode).Should().BeFalse("the appearance stays light");
            _ = painted.Should().Be(2, "an accent alone repaints too");
         }
         finally
         {
            ThemeService.ThemeChanged -= count;
         }
      }

      [TestMethod]
      public void PaintAccent_RecolorsTheAccentResources_KeepingTheirOpacity()
      {
         Color mint = Color.FromRgb(0x6E, 0xE7, 0xC8);
         Color violet = Color.FromRgb(0xC9, 0xA7, 0xFF);
         ResourceDictionary colors = new()
         {
            ["AccentBrush"] = new SolidColorBrush(mint),
            ["AccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(0x1F, mint.R, mint.G, mint.B)),
            ["ChangedBrush"] = new SolidColorBrush(Color.FromArgb(0x0D, mint.R, mint.G, mint.B)),
            ["EditedBorderBrush"] = new SolidColorBrush(Color.FromArgb(0x80, mint.R, mint.G, mint.B)),
            ["Glow.SoftColor"] = mint,
            ["AccentForegroundBrush"] = new SolidColorBrush(Color.FromRgb(0x08, 0x08, 0x0A)),
            [ThemeService.AccentChoiceKey(AccentPreferences.VioletCode)] = new SolidColorBrush(violet),
         };

         ThemeService.PaintAccent(colors, AccentPreferences.VioletCode);

         _ = _color(colors, "AccentBrush").Should().Be(violet);
         _ = _color(colors, "AccentSoftBrush").Should().Be(Color.FromArgb(0x1F, violet.R, violet.G, violet.B));
         _ = _color(colors, "ChangedBrush").Should().Be(Color.FromArgb(0x0D, violet.R, violet.G, violet.B));
         _ = _color(colors, "EditedBorderBrush").Should().Be(Color.FromArgb(0x80, violet.R, violet.G, violet.B));
         _ = ((Color)colors["Glow.SoftColor"]).Should().Be(violet);
         _ = _color(colors, "AccentForegroundBrush").Should().Be(Color.FromRgb(0x08, 0x08, 0x0A), "text on the accent keeps its colour");

         // A choice the dictionary does not hold leaves it as it is.
         ThemeService.PaintAccent(colors, "NotAnAccent");
         _ = _color(colors, "AccentBrush").Should().Be(violet);
      }

      [STATestMethod]
      /*
       * Both theme dictionaries give every accent choice a colour, the default
       * one being the theme's own accent; painting a choice recolors the
       * dictionary's accent brushes with it.
      */
      public void ThemeDictionaries_HoldEveryAccentChoice()
      {
         // Registers the pack://application: package (the type initializer of
         // Application does), without creating an Application.
         _ = Application.Current;

         foreach (string file in new[] { "DarkTheme.xaml", "LightTheme.xaml" })
         {
            ResourceDictionary colors = new()
            {
               Source = new Uri($"pack://application:,,,/Upsilon.Apps.Passkey.GUI.WPF;component/Themes/{file}", UriKind.Absolute),
            };

            foreach (AppAccentOption option in AccentPreferences.Options)
            {
               _ = colors[ThemeService.AccentChoiceKey(option.Code)].Should().BeOfType<SolidColorBrush>(because: $"{file} {option.Code}");
            }

            _ = _color(colors, ThemeService.AccentChoiceKey(AccentPreferences.DefaultCode))
               .Should().Be(_color(colors, "AccentBrush"), because: file);

            Color pink = _color(colors, ThemeService.AccentChoiceKey(AccentPreferences.PinkCode));
            ThemeService.PaintAccent(colors, AccentPreferences.PinkCode);
            _ = _color(colors, "AccentBrush").Should().Be(pink, because: file);
            _ = ((Color)colors["Glow.SoftColor"]).Should().Be(pink, because: file);
         }
      }

      private static Color _color(ResourceDictionary colors, string key)
         => ((SolidColorBrush)colors[key]).Color;
   }
}
