using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using Upsilon.Apps.Passkey.GUI.WPF.Views;

namespace Upsilon.Apps.Passkey.GUI.WPF.Adapters
{
   /// <summary>
   /// The vault is a modal over the hidden login window: <see cref="ShowVaultAsync"/>
   /// blocks until it closed.
   /// </summary>
   internal sealed class WpfShellNavigator(MainWindow login) : IShellNavigator
   {
      private readonly MainWindow _login = login ?? throw new ArgumentNullException(nameof(login));

      public Task ShowVaultAsync(VaultSurface vault)
      {
         _login.HideForVault();
         UserServicesView view = new(vault);
         try
         {
            _ = AppServices.Dialogs.ShowDialog(view);
         }
         catch
         {
            // A window that failed to open stays in Application.Windows, with its
            // fields, until it is closed. Its session ends first: it asks nothing then.
            try
            {
               vault.OnClosed();
            }
            finally
            {
               view.Close();
            }

            throw;
         }

         return Task.CompletedTask;
      }

      public void CloseSessionViews()
      {
         AppServices.Dialogs.Close<AccountPasswordsAlertView>();
         AppServices.Dialogs.Close<DuplicatedPasswordsAlertView>();
         AppServices.Dialogs.Close<SecuritySettingsAlertView>();
         AppServices.Dialogs.Close<PasskeyQualityAlertView>();
         AppServices.Dialogs.Close<UserActivitiesView>();
      }

      public void ShowLogin() => _login.ShowAfterVault();
   }
}
