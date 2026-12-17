using System.Windows;
using Upsilon.Apps.Passkey.GUI.WPF.Adapters;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using CredentialEntryStep = Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools.CredentialEntryStep;
using CredentialsConfirmationViewModel = Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools.CredentialsConfirmationViewModel;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Interaction logic for CredentialsConfirmationView.xaml
   /// </summary>
   internal sealed partial class CredentialsConfirmationView : Window, ILanguageAware
   {
      private readonly CredentialsConfirmationViewModel _viewModel;
      private readonly PasswordBoxSecretInput _passwordInput;

      private CredentialsConfirmationView(IEnumerable<string> credentials, bool isNew)
      {
         InitializeComponent();
         _passwordInput = new PasswordBoxSecretInput(_password_PB);

         DataContext = _viewModel = new CredentialsConfirmationViewModel(credentials, isNew);
         _viewModel.CloseRequested += (s, e) => DialogResult = true;

         _ = _username_TB.Focus();

         _username_TB.KeyUp += _username_TB_KeyUp;
         _password_PB.KeyUp += _password_PB_KeyUp;

         Loaded += (s, e) => this.PostLoadSetup();
         Closed += (s, e) =>
         {
            _clearInputs();
            _viewModel.OnClosed();
         };
      }

      public void OnLanguageChanged()
         => _viewModel.OnLanguageChanged();

      /// <summary>
      /// Shows the prompt as a modal owned by the active window, so it closes with
      /// that window (the vault window on auto-logout) and the answer is then false.
      /// </summary>
      public static bool ShowConfirmationDialog(IEnumerable<string> credentials, bool isNew)
      {
         CredentialsConfirmationView view = new(credentials, isNew);
         try
         {
            _ = AppServices.Dialogs.ShowDialog(view);
            return view._viewModel.Result;
         }
         finally
         {
            // Also when showing fails: the expected credentials never outlive the prompt.
            view._viewModel.OnClosed();
         }
      }

      private void _username_TB_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
      {
         if (e.SystemKey != System.Windows.Input.Key.None)
         {
            return;
         }

         if (e.Key == System.Windows.Input.Key.Enter)
         {
            // Completed: CloseRequested closed the dialog. Ignored: blank, nothing to do.
            if (_viewModel.SubmitUsername(_username_TB.Text) == CredentialEntryStep.Next)
            {
               _ = _password_PB.Focus();
               _clearInputs();
            }
         }
         else if (e.Key == System.Windows.Input.Key.Escape)
         {
            // Escape resets a poisoned / in-progress sequence; it does not close the dialog.
            _clearCredentials();
         }
      }

      private void _password_PB_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
      {
         if (e.SystemKey != System.Windows.Input.Key.None)
         {
            return;
         }

         if (e.Key == System.Windows.Input.Key.Enter)
         {
            // Completed: CloseRequested closed the dialog. Ignored: empty, nothing to do.
            if (_viewModel.SubmitPasskey(_passwordInput) == CredentialEntryStep.Next)
            {
               _clearInputs();
            }
         }
         else if (e.Key == System.Windows.Input.Key.Escape)
         {
            // Escape resets a poisoned / in-progress sequence; it does not close the dialog.
            _clearCredentials();
         }
      }

      private void _clearInputs()
      {
         _username_TB.Text = string.Empty;
         _password_PB.Clear();
      }

      private void _clearCredentials()
      {
         // Intentional restart after poison (login parity); cancel is close / X only.
         _viewModel.ClearCredentials();
         _ = _username_TB.Focus();
         _clearInputs();
      }
   }
}
