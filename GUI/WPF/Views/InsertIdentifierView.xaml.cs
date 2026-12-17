using System.Windows;
using System.Windows.Controls;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using InsertIdentifierViewModel = Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools.InsertIdentifierViewModel;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Interaction logic for InsertIdentifierView.xaml
   /// </summary>
   internal sealed partial class InsertIdentifierView : Window
   {
      private readonly InsertIdentifierViewModel _viewModel;

      private InsertIdentifierView(IEnumerable<IIdentifier> identifiers, IIdentifier? identifier)
      {
         InitializeComponent();

         DataContext = _viewModel = new(identifiers, identifier);
         _viewModel.CloseRequested += (s, e) => DialogResult = true;
         Closed += (s, e) => _viewModel.OnClosed();

         foreach (RadioButton button in _identifierTypes_SP.Children.OfType<RadioButton>())
         {
            button.IsChecked = _typeOf(button) == _viewModel.Type;
         }

         _identifiers_LB.ItemsSource = _viewModel.Identifiers;
         _ = _identifier_TB.Focus();

         Loaded += (s, e) => this.PostLoadSetup();
      }

      internal static IIdentifier? InsertIdentifierDialog(IEnumerable<IIdentifier> identifiers, IIdentifier? identifier = null)
      {
         InsertIdentifierView insertIdentifierView = new(identifiers, identifier);
         _ = AppServices.Dialogs.ShowDialog(insertIdentifierView);
         return insertIdentifierView._viewModel.Result;
      }

      private void _identifier_TextBox_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
      {
         if (e.Key == System.Windows.Input.Key.Escape)
         {
            _viewModel.Cancel();
         }
         else if (e.Key == System.Windows.Input.Key.Enter)
         {
            _viewModel.Submit();
         }
      }

      private void _identifiers_LB_SelectionChanged(object sender, SelectionChangedEventArgs e)
      {
         if (_identifiers_LB.SelectedItem is string value)
         {
            _viewModel.Pick(value);
         }
      }

      private void _insertIdentifierType_RadioButton_Checked(object sender, RoutedEventArgs e)
         => _viewModel.Type = _typeOf((RadioButton)sender);

      /// <summary>The type a radio stands for: its Tag names it, and "All" is the sentinel.</summary>
      private static IdentifierType _typeOf(RadioButton button)
         => button.Tag is string tag && Enum.TryParse(tag, ignoreCase: false, out IdentifierType type)
            ? type
            : InsertIdentifierViewModel.AllIdentifierType;
   }
}
