using FluentAssertions;
using System.Globalization;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.WPF.Themes;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// User settings preview theme and language as soon as they are picked and
   /// put the saved ones back when closed without saving. With no vault open,
   /// those are Windows' (faked here as dark and English).
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class SettingsPreviewTests
   {
      private CultureInfo _culture = CultureInfo.CurrentUICulture;
      private Func<string> _detectSystemLanguageCode = LocalizationService.DetectSystemLanguageCode;

      [TestInitialize]
      public void Initialize()
      {
         GuiTestServices.Install();
         Upsilon.Apps.Passkey.GUI.Presentation.Services.AppServices.Theme = new Upsilon.Apps.Passkey.GUI.WPF.Adapters.WpfThemePlatform();
         _culture = CultureInfo.CurrentUICulture;
         _detectSystemLanguageCode = LocalizationService.DetectSystemLanguageCode;

         ThemeService.DetectSystemLightTheme = static () => false;
         LocalizationService.DetectSystemLanguageCode = static () => LocalizationService.DefaultLanguageCode;
         _ = ThemeService.Apply(ThemeService.SystemCode);
         _ = LocalizationService.Apply(LocalizationService.SystemCode);
      }

      [TestCleanup]
      public void Cleanup()
      {
         LocalizationService.DetectSystemLanguageCode = _detectSystemLanguageCode;
         ThemeService.DetectSystemLightTheme = static () => false;
         _ = ThemeService.Apply(ThemeService.DarkCode);
         _ = LocalizationService.Apply(_culture.TwoLetterISOLanguageName);
         ThemeService.Shutdown();
         Upsilon.Apps.Passkey.GUI.Presentation.Services.AppServices.Theme = null;
         GuiTestServices.Reset();
      }

      [TestMethod]
      public void UserSettings_ThemeAndLanguage_PreviewAndRevert()
      {
         UserSettingsViewModel vm = new(GuiTestServices.GetSettingsAccess());

         vm.SelectedTheme = vm.Themes.First(t => t.Code == ThemeService.LightCode);
         vm.SelectedLanguage = vm.Languages.First(l => l.Code == "fr");

         _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.LightCode, "the pick is shown before saving");
         _ = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Should().Be("fr");

         vm.EndPreview();

         _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.DarkCode, "no vault is open: back to Windows' theme");
         _ = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Should().Be(LocalizationService.DefaultLanguageCode, "and Windows' language");
      }

      [TestMethod]
      public void UserSettings_SystemTheme_PreviewsWindowsTheme()
      {
         ThemeService.DetectSystemLightTheme = static () => true;
         UserSettingsViewModel vm = new(GuiTestServices.GetSettingsAccess());
         _ = vm.SelectedTheme.Code.Should().Be(ThemeService.SystemCode, "without a theme of its own, Windows' shows");

         vm.SelectedTheme = vm.Themes.First(t => t.Code == ThemeService.DarkCode);
         _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.DarkCode);

         vm.SelectedTheme = vm.Themes[0];
         _ = ThemeService.CurrentAppearance.Should().Be(ThemeService.LightCode, "System follows Windows");

         vm.EndPreview();
      }
   }
}
