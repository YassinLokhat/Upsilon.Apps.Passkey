using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Goes from the login to the vault and back: language and theme of the vault,
   /// then the vault view until it closes, then the login look again. Owned by the
   /// host's login view. UI thread only.
   /// </summary>
   internal sealed class ShellCoordinator : IDisposable
   {
      private readonly LoginViewModel _login;
      private readonly IShellNavigator _navigator;
      private readonly Func<bool> _isUpdateBusy;
      private bool _disposed;

      /// <summary>Creates the coordinator of one login view.</summary>
      /// <param name="login">The login whose vault is shown.</param>
      /// <param name="navigator">The host's views.</param>
      /// <param name="isOfflineLeakFilterBusy">
      /// Whether an offline leak filter update runs; defaults to
      /// <see cref="AppServices.OfflineLeakFilterUpdate"/>.
      /// </param>
      public ShellCoordinator(LoginViewModel login, IShellNavigator navigator, Func<bool>? isOfflineLeakFilterBusy = null)
      {
         _login = login ?? throw new ArgumentNullException(nameof(login));
         _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
         _isUpdateBusy = isOfflineLeakFilterBusy ?? (static () => AppServices.OfflineLeakFilterUpdate.IsBusy);

         // Without a dispatcher, an auto-logout would close the vault from Core's timer thread.
         if (AppServices.Ui is null)
         {
            throw new InvalidOperationException("No UI dispatcher registered.");
         }
      }

      /// <summary>The open vault, or <see langword="null"/> at the login.</summary>
      public VaultSurface? Vault { get; private set; }

      /// <summary>
      /// Shows the vault the login just opened and completes once it closed and its
      /// session ended. Call it once <see cref="LoginViewModel.SubmitPasskeyAsync"/>
      /// returned <see langword="true"/>, never from <see cref="LoginViewModel.LoggedIn"/>.
      /// The login is shown again after a logout or the end of the session, and
      /// whenever this fails. After any other result the host exits
      /// (<see cref="AppExitCoordinator.ExitAfterVault"/>). A vault whose last changes
      /// may be lost always returns to the login, which tells it: the app does not
      /// exit then, even when the user asked for it.
      /// </summary>
      public async Task<VaultEnd> ShowVaultAsync()
      {
         ObjectDisposedException.ThrowIf(_disposed, this);
         if (Vault is not null)
         {
            throw new InvalidOperationException("A vault is already open.");
         }

         // Until the vault closed properly: whatever fails, the login comes back.
         VaultEnd end = VaultEnd.SessionEnded;

         // The session may have ended since the login returned.
         if (!_login.IsLoggedIn
            || _login.Database is not { User: not null } database
            || !ReferenceEquals(AppServices.Session.Database, database))
         {
            return _returnToLogin(end);
         }

         try
         {
            AppServices.Session.ApplySessionLanguage();
            AppServices.Session.ApplySessionAppearance();

            Vault = new VaultSurface(database, _navigator, _isUpdateBusy);
            if (!Vault.IsCloseRequested)
            {
               _login.ClearCredentials();
               await _navigator.ShowVaultAsync(Vault).ConfigureAwait(true);
            }

            // The view is gone. It did this already, unless it failed on the way.
            Vault.OnClosed();
            end = Vault.End;
         }
         finally
         {
            end = _closeVault(end);
         }

         return end;
      }

      /// <summary>
      /// The login view is gone: an open vault is torn down and the login is not
      /// shown again.
      /// </summary>
      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;
         Vault?.Dispose();
      }

      // Returns how the vault ended after all: only its session's end tells whether it could be written.
      private VaultEnd _closeVault(VaultEnd end)
      {
         try
         {
            // A vault whose view could not be shown still holds its session.
            Vault?.OnClosed();
         }
         finally
         {
            Vault = null;
            if (!_disposed)
            {
               end = _returnToLogin(end);
            }
         }

         return end;
      }

      private VaultEnd _returnToLogin(VaultEnd end)
      {
         bool showLogin = true;
         try
         {
            // First, since it also ends the login's session if it is still open.
            _login.Reset();
            end = _login.HasCloseFailure ? VaultEnd.SessionEnded : end;

            // forceRefresh: the end of the session may already have switched language
            // and theme while the login view was hidden, whose bindings then missed
            // it. Windows' own, unless a session runs on another vault (unknown
            // values fall back to Windows and the default accent).
            _ = LocalizationService.Apply(AppServices.Session.User?.Settings.Language, forceRefresh: true);
            AppServices.Session.ApplySessionAppearance(forceRefresh: true);

            showLogin = end is VaultEnd.Logout or VaultEnd.SessionEnded;
         }
         finally
         {
            // Also after a failure: the host does not exit then, and needs a view.
            if (showLogin)
            {
               _navigator.ShowLogin();
               _login.TellCloseProblems();
            }
         }

         return end;
      }
   }
}
