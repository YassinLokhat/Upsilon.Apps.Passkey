using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Temporary start page: tries the theme, the accent, the language and the shared controls. A Debug
   /// build also has a button for each way an error can go when nothing expected it.
   /// </summary>
   internal sealed partial class TrialPage : ContentPage
   {
      private static readonly TimeSpan _clearAfter = TimeSpan.FromSeconds(10);
      private static readonly TrialClipboard _clipboard = new();

      // The lists are being filled: nobody chose anything.
      private bool _isFilling;

      public TrialPage()
      {
         AppServices.Clipboard ??= new ClipboardService(_clipboard);
         InitializeComponent();

         _title.Text = AppServices.Info.Title;
         _code.Modules = QrCode.Generate(AppServices.Info.Title);
         _fillLists();
         _addFailures();

         Loaded += (_, _) => LocalizationService.LanguageChanged += _onLanguageChanged;
         Unloaded += (_, _) => LocalizationService.LanguageChanged -= _onLanguageChanged;
      }

      private void _onLanguageChanged(object? sender, EventArgs e) => _fillLists();

      private void _fillLists()
      {
         _isFilling = true;
         _fill(_themes, [.. ThemePreferences.Options]);
         _fill(_accents, [.. AccentPreferences.Options]);
         _fill(_languages, [.. LocalizationService.Supported]);
         _isFilling = false;
      }

      private static void _fill<T>(Picker picker, List<T> options)
      {
         int selected = Math.Max(picker.SelectedIndex, 0);
         picker.ItemsSource = options;
         picker.SelectedIndex = selected;
      }

      private void _look_Changed(object? sender, EventArgs e)
      {
         if (!_isFilling && _themes.SelectedItem is AppThemeOption theme && _accents.SelectedItem is AppAccentOption accent)
         {
            AppServices.Theme?.Apply(theme.Code, accent.Code);
         }
      }

      private void _language_Changed(object? sender, EventArgs e)
      {
         if (!_isFilling && _languages.SelectedItem is AppLanguage language)
         {
            _ = LocalizationService.Apply(language.Code);
         }
      }

      private void _copy_Clicked(object? sender, EventArgs e)
         => AppServices.Clipboard?.SetText(AppServices.Info.Title, _clearAfter);

      partial void _addFailures();
   }
}
