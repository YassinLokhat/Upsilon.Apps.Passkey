using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings
{
   /// <summary>
   /// The right to open the user settings once. Only <see cref="RequestAsync"/> gives it, after
   /// the credentials of the open vault were typed again, and
   /// <see cref="UserSettingsViewModel"/> cannot be created without it: no host can skip the
   /// question. It is worth nothing on another vault.
   /// </summary>
   internal sealed class UserSettingsAccess
   {
      private bool _isUsed;

      private UserSettingsAccess(IDatabase? database) => Database = database;

      /// <summary>The vault whose settings may open, or <c>null</c> for a new user.</summary>
      public IDatabase? Database { get; }

      /// <summary>
      /// Asks for the current username and passkeys of the open vault. Without a session (a new
      /// user), there is nothing to ask.
      /// </summary>
      /// <returns>
      /// <c>null</c> when the user gave up, or when the vault closed meanwhile: its settings would
      /// open as a new user's.
      /// </returns>
      public static async Task<UserSettingsAccess?> RequestAsync()
      {
         UserSettingsAccess access = new(AppServices.Session.Database);
         return access.Database is null || await access.ConfirmAsync().ConfigureAwait(true) ? access : null;
      }

      /// <summary>The settings open with it. Once only: opening them again asks again.</summary>
      /// <exception cref="InvalidOperationException">Settings were opened with it already.</exception>
      public void Use()
      {
         if (_isUsed)
         {
            throw new InvalidOperationException("The settings need a new access each time they open.");
         }

         _isUsed = true;
      }

      /// <summary>
      /// Asks for the same credentials again, before the username or the passkeys change and
      /// before the vault is deleted.
      /// </summary>
      /// <returns><see langword="true"/> when they match and that same vault is still open.</returns>
      public async Task<bool> ConfirmAsync()
      {
         if (Database?.User is not { } user)
         {
            return false;
         }

         IDialogService dialogs = AppServices.Dialogs ?? throw new InvalidOperationException("No dialog service registered.");
         string[] credentials = [user.Username, .. user.Passkeys];
         try
         {
            return await dialogs.ShowAsync(new ConfirmCredentialsRequest(credentials, IsNew: false)).ConfigureAwait(true)
               && _isStillOpen();
         }
         finally
         {
            Array.Clear(credentials);
         }
      }

      // Read once the question is answered: the vault can close meanwhile, and another one open.
      private bool _isStillOpen()
         => Database is { User: not null } && ReferenceEquals(AppServices.Session.Database, Database);
   }
}
