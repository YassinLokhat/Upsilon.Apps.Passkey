using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.WPF.Themes;

using AppServices = Upsilon.Apps.Passkey.GUI.WPF.Services.AppServices;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Interaction logic for UserSettingsView.xaml
   /// </summary>
   internal sealed partial class UserSettingsView : Window, IThemeAware, ILanguageAware, IDisposable
   {
      private readonly UserSettingsViewModel _viewModel;
      private bool _isClosing;

      /// <summary>Opens the settings with the right to (<see cref="ShowUserSettingsAsync"/>).</summary>
      public UserSettingsView(UserSettingsAccess access)
      {
         InitializeComponent();

         DataContext = _viewModel = new UserSettingsViewModel(access);
         _viewModel.CloseRequested += _viewModel_CloseRequested;
         _viewModel.PropertyChanged += _viewModel_PropertyChanged;
         _passwordsContainer.Bind(_viewModel.Passkeys);

         _deleteUser_MI.Visibility
            = _import_MI.Visibility
            = _export_MI.Visibility
            = _viewActivities_MI.Visibility
            = _viewModel.IsNewUser ? Visibility.Collapsed : Visibility.Visible;

         // The binding already shows the username: select it so typing replaces
         // it (assigning SelectedText would insert a second copy at the caret).
         _username_TB.SelectAll();
         _ = _username_TB.Focus();

         Loaded += _window_Loaded;
         Closed += _window_Closed;
      }

      public void OnLanguageChanged()
         => this.ForwardToDataContext();

      public void OnThemeChanged()
         => _viewModel.OnThemeChanged();

      /// <summary>
      /// The <c>UserSettingsRequest</c> handler: asks for the access
      /// (<see cref="UserSettingsAccess.RequestAsync"/>), then shows the settings
      /// as an owned modal.
      /// </summary>
      public static async Task ShowUserSettingsAsync()
      {
         if (await UserSettingsAccess.RequestAsync().ConfigureAwait(true) is not { } access)
         {
            return;
         }

         using UserSettingsView view = new(access);
         _ = AppServices.Dialogs.ShowDialog(view);
      }

      // Awaited: a failure surfaces on the dispatcher, as in the other views.
      public static async void ShowUserSettings() => await ShowUserSettingsAsync().ConfigureAwait(true);

      private void _viewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
      {
         if (e.PropertyName == nameof(UserSettingsViewModel.IsBusy))
         {
            this.SetIsBusy(_viewModel.IsBusy);
         }
      }

      private void _window_Loaded(object? sender, RoutedEventArgs e)
      {
         this.PostLoadSetup();

         // The session ended before this view listened to CloseRequested.
         if (_viewModel.IsCloseRequested)
         {
            _viewModel_CloseRequested(this, EventArgs.Empty);
         }
      }

      private void _viewModel_CloseRequested(object? sender, EventArgs e)
      {
         // Synchronous: after a credential change or a delete, the view model
         // ends the session right after, and DatabaseClosed must reach
         // UserServicesView without this modal on top.
         if (!_isClosing && IsLoaded)
         {
            DialogResult = true;
         }
      }

      private void _window_Closed(object? sender, EventArgs e)
      {
         _isClosing = true;
         _viewModel.CloseRequested -= _viewModel_CloseRequested;
         _viewModel.PropertyChanged -= _viewModel_PropertyChanged;
         _passwordsContainer.Unbind();

         // Live preview of theme / language / alerts: kept when saved, reverted
         // otherwise. Then disposes the view model.
         _viewModel.OnClosed();
      }

      public void Dispose() => _viewModel.Dispose();

      private void _value_TextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
         => NumericTextBoxHelper.PreviewTextInput(sender, e);

      private void _value_TextBox_Pasting(object sender, DataObjectPastingEventArgs e)
         => NumericTextBoxHelper.Pasting(sender, e);

      private void _value_TextBox_TextChanged(object sender, TextChangedEventArgs e)
         => NumericTextBoxHelper.TextChanged(sender, e);
   }
}
