using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using PasswordGeneratorViewModel = Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools.PasswordGeneratorViewModel;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Interaction logic for PasswordGenerator.xaml
   /// </summary>
   internal sealed partial class PasswordGenerator : Window, ILanguageAware
   {
      private readonly PasswordGeneratorViewModel _viewModel;

      internal PasswordGenerator()
      {
         InitializeComponent();

         DataContext = _viewModel = new PasswordGeneratorViewModel();
         _viewModel.CloseRequested += (s, e) => DialogResult = true;

         Loaded += (s, e) => this.PostLoadSetup();
         // A generated password is copied at once only while this window is
         // the active one.
         Activated += (s, e) => _viewModel.IsActive = true;
         Deactivated += (s, e) => _viewModel.IsActive = false;
         Closed += (s, e) => _viewModel.OnClosed();
      }

      public void OnLanguageChanged()
         => _viewModel.OnLanguageChanged();

      public static string? ShowGeneratePasswordDialog()
      {
         PasswordGenerator passwordGenerator = new();
         _ = AppServices.Dialogs.ShowDialog(passwordGenerator);
         return passwordGenerator._viewModel.Result;
      }

      private void _length_TextBox_TextChanged(object sender, TextChangedEventArgs e)
      {
         NumericTextBoxHelper.TextChanged(sender, e);
      }

      private void _length_TextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
      {
         NumericTextBoxHelper.PreviewTextInput(sender, e);
      }

      private void _length_TextBox_Pasting(object sender, DataObjectPastingEventArgs e)
      {
         NumericTextBoxHelper.Pasting(sender, e);
      }
   }
}
