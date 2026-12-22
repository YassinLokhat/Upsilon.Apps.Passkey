using System.Windows;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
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
         try
         {
            _ = AppServices.Dialogs.ShowDialog(new UserServicesView(vault));
         }
         catch
         {
            // A window that failed to open, or to be built, stays in
            // Application.Windows, with its fields, until it is closed: the app would
            // never end. Its session ends first: it asks nothing then.
            Teardown.RunAll(vault.OnClosed, _closeVaultWindow);
            throw;
         }

         return Task.CompletedTask;
      }

      public void CloseSessionViews() => Teardown.RunAll(
         AppServices.Dialogs.Close<AccountPasswordsAlertView>,
         AppServices.Dialogs.Close<DuplicatedPasswordsAlertView>,
         AppServices.Dialogs.Close<SecuritySettingsAlertView>,
         AppServices.Dialogs.Close<PasskeyQualityAlertView>,
         AppServices.Dialogs.Close<UserActivitiesView>);

      public void ShowLogin() => _login.ShowAfterVault();

      // Looked up: nothing refers to a window whose constructor failed.
      private static void _closeVaultWindow() => Application.Current.Windows.OfType<UserServicesView>().CloseAll();
   }
}
