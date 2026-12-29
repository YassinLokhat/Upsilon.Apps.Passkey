using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// Host views behind <see cref="Services.ShellCoordinator"/>: the login, the
   /// vault and what a session opens beside it. Called on the UI thread.
   /// </summary>
   internal interface IShellNavigator
   {
      /// <summary>
      /// Hides the login view, whose credential inputs are empty by then, and shows
      /// the vault view on <see cref="VaultSurface.ViewModel"/>. The task completes
      /// once the view is gone, and fails when it could not be shown: either way the
      /// coordinator then ends the session. It may block until then (WPF modal).
      /// See <see cref="VaultSurface"/> for what the view reports back.
      /// </summary>
      Task ShowVaultAsync(VaultSurface vault);

      /// <summary>
      /// Closes the views the session opened beside the vault (alerts, activities)
      /// and the dialogs they own. Called before a logout or an exit ends the
      /// session; when the session ended by itself, its database is already closed.
      /// </summary>
      void CloseSessionViews();

      /// <summary>Shows the login view again; does nothing once it closed for good.</summary>
      void ShowLogin();
   }
}
