using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.WPF.Adapters;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;

using AppServices = Upsilon.Apps.Passkey.GUI.WPF.Services.AppServices;

namespace Upsilon.Apps.Passkey.GUI.WPF
{
   /// <summary>
   /// Interaction logic for MainWindow.xaml. The progressive login itself lives in
   /// the shared <see cref="LoginViewModel"/>, the way to the vault and back in the
   /// shared <see cref="ShellCoordinator"/>, and the exit in the shared
   /// <see cref="AppExitCoordinator"/>; this window keeps focus and the credential
   /// boxes.
   /// </summary>
   internal sealed partial class MainWindow : Window, ILanguageAware, IDisposable
   {
      private readonly LoginViewModel _viewModel;
      private readonly PasswordBoxSecretInput _passkeyInput;
      private readonly ShellCoordinator _shell;
      private readonly AppExitCoordinator _exit;
      private bool _disposed;

      // Closed, closing, or hidden until the update ends: no focus, and never shown again.
      private bool _isLeaving => _disposed || _exit.IsLeaving;

      public MainWindow()
      {
         InitializeComponent();
         _passkeyInput = new PasswordBoxSecretInput(_password_PB);

         DataContext = _viewModel = new LoginViewModel();
         _viewModel.CredentialsReset += _viewModel_CredentialsReset;
         _viewModel.CredentialsCleared += _viewModel_CredentialsCleared;
         _viewModel.ErrorReported += _viewModel_ErrorReported;
         _viewModel.PropertyChanged += _viewModel_PropertyChanged;
         _shell = new ShellCoordinator(_viewModel, new WpfShellNavigator(this));
         _exit = new AppExitCoordinator(new WpfAppExitHost(this), _viewModel);

         _username_TB.KeyUp += _credential_KeyUp;
         _password_PB.KeyUp += _credential_KeyUp;
         Loaded += _mainWindow_Loaded;
         Closing += _window_Closing;
         Closed += _window_Closed;
      }

      public void OnLanguageChanged() => this.ForwardToDataContext();

      private async void _mainWindow_Loaded(object sender, RoutedEventArgs e)
      {
         this.PostLoadSetup();
         _focusCredential();

         if (AppBootstrapper.TryConsumeConfigLoadError())
         {
            AppServices.Dialogs.Warn(Strings.Msg_ConfigFileError, Strings.Title_ConfigFileError);
         }

         // The app may leave while the warning is up: no vault opens any more.
         if (_isLeaving)
         {
            return;
         }

         string[] args = Environment.GetCommandLineArgs();
         await _viewModel.ApplyCommandLineAsync(args).ConfigureAwait(true);

         // Like a typed username, a failed one from the command line stays in the box.
         if (!_viewModel.DatabaseOpened && args.Length > 2 && args[2] is { Length: > 0 } username)
         {
            _username_TB.Text = username;
            _username_TB.CaretIndex = username.Length;
         }

         _afterSubmit();
      }

      private void _window_Closing(object? sender, CancelEventArgs e)
      {
         if (_exit.OnMainClosing())
         {
            return;
         }

         // The exit prompt is shown once Closing has returned: until then, WPF
         // refuses to show or close this window, so no answer could be applied.
         e.Cancel = true;
         _ = Dispatcher.BeginInvoke(_requestExitAsync);
      }

      private async void _requestExitAsync() => await _exit.RequestExitAsync().ConfigureAwait(true);

      private void _window_Closed(object? sender, EventArgs e) => Dispose();

      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;
         _viewModel.CredentialsReset -= _viewModel_CredentialsReset;
         _viewModel.CredentialsCleared -= _viewModel_CredentialsCleared;
         _viewModel.ErrorReported -= _viewModel_ErrorReported;
         _viewModel.PropertyChanged -= _viewModel_PropertyChanged;
         _clearCredentials();

         // Closes a half-open vault; an open or a login still running is closed by the ViewModel.
         _viewModel.Reset();
         _viewModel.Dispose();
         AppServices.Session.EndSession();
         _shell.Dispose();
         _exit.Dispose();
      }

      private async void _credential_KeyUp(object sender, KeyEventArgs e)
      {
         // A second Enter would race the progressive stack, and Escape would
         // close a vault that the running open is about to publish. Once the app
         // leaves, no vault opens any more.
         if (_viewModel.IsBusy || _isLeaving)
         {
            return;
         }

         if (e.Key == Key.Enter)
         {
            if (ReferenceEquals(sender, _username_TB))
            {
               await _viewModel.SubmitUsernameAsync(_username_TB.Text).ConfigureAwait(true);
            }
            else if (await _viewModel.SubmitPasskeyAsync(_passkeyInput).ConfigureAwait(true))
            {
               // Shown from here, not from LoggedIn, so the modal never nests inside the ViewModel call.
               _exit.ExitAfterVault(await _shell.ShowVaultAsync().ConfigureAwait(true));
               return;
            }

            _afterSubmit();
         }
         else if (e.Key == Key.Escape)
         {
            _viewModel.Reset();
         }
         else
         {
            _viewModel.NotifyCredentialInput(_username_TB.Text.Length != 0);
         }
      }

      private void _afterSubmit()
      {
         if (_isLeaving)
         {
            return;
         }

         if (_viewModel.DatabaseOpened)
         {
            _username_TB.Clear();
         }

         _viewModel.NotifyCredentialInput(_username_TB.Text.Length != 0);
         _focusCredential();
      }

      /// <summary>The vault takes over; the credential boxes are empty by then.</summary>
      internal void HideForVault() => Hide();

      /// <summary>Back from the vault. Nothing when the app leaves, or once this window closed.</summary>
      internal void ShowAfterVault()
      {
         if (!_isLeaving)
         {
            Show();

            // The reset came first, while this window was hidden and could not have the focus.
            _focusCredential();
         }
      }

      private void _viewModel_CredentialsReset(object? sender, EventArgs e)
      {
         _clearCredentials();
         _focusCredential();
      }

      private void _viewModel_CredentialsCleared(object? sender, EventArgs e) => _clearCredentials();

      private void _viewModel_ErrorReported(object? sender, LoginErrorEventArgs e)
      {
         // An open or a login that fails once the app leaves is only logged.
         if (!_isLeaving)
         {
            AppServices.Dialogs.Warn(e.Message, e.Title);
         }
      }

      private void _viewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
      {
         if (e.PropertyName == nameof(LoginViewModel.IsBusy))
         {
            this.SetIsBusy(_viewModel.IsBusy);
         }
      }

      private void _clearCredentials()
      {
         _username_TB.Clear();
         _passkeyInput.Clear();
      }

      private void _focusCredential()
      {
         if (_isLeaving)
         {
            return;
         }

         _ = _viewModel.DatabaseOpened ? _password_PB.Focus() : _username_TB.Focus();
      }
   }
}
