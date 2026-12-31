using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Temporary start page: tries the theme, the accent, the language, the shared controls and the
   /// dialogs. A Debug build also has a button for each way an error can go when nothing expected it,
   /// and two dialogs of the login, which a late return closes.
   /// </summary>
   internal sealed partial class TrialPage : ContentPage
   {
      private const int QR_CODE_DELAY_MILLISECONDS = 10_000;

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

      private async void _showQrCode_Clicked(object? sender, EventArgs e)
         => _ = await _dialogs.ShowAsync(new ShowQrCodeRequest(AppServices.Info.Title, QR_CODE_DELAY_MILLISECONDS)).ConfigureAwait(true);

      // As the deletion of a vault does: two questions in a row, then a message.
      private async void _ask_Clicked(object? sender, EventArgs e)
      {
         if (await _confirmAsync(Strings.Msg_DeleteUserConfirm1).ConfigureAwait(true)
            && await _confirmAsync(Strings.Msg_DeleteUserConfirm2).ConfigureAwait(true))
         {
            string text = Strings.Format(nameof(Strings.Msg_UserDeleted), AppServices.Info.Title);
            await _dialogs.InfoAsync(text, Strings.Title_Success).ConfigureAwait(true);
         }
      }

      private static async Task<bool> _confirmAsync(string text)
         => await _dialogs.ConfirmAsync(text, Strings.Title_ConfirmationRequired, DialogButtons.YesNo, DialogIcon.Warning).ConfigureAwait(true) == DialogResult.Yes;

      private void _copy_Clicked(object? sender, EventArgs e)
         => AppServices.Clipboard?.SetText(AppServices.Info.Title, _clearAfter);

      private static IDialogService _dialogs => AppServices.Dialogs ?? throw new InvalidOperationException("No dialog service registered.");

      partial void _addFailures();
   }
}
