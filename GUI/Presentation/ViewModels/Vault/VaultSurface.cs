using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   /// <summary>Why the vault view closed, which decides what the host shows next.</summary>
   internal enum VaultEnd
   {
      /// <summary>The user closed the view: exit the app.</summary>
      Exit,

      /// <summary>Exit and let the running offline leak filter update finish.</summary>
      ExitContinueUpdate,

      /// <summary>Exit and cancel the running offline leak filter update.</summary>
      ExitCancelUpdate,

      /// <summary>The user logged out: back to the login.</summary>
      Logout,

      /// <summary>
      /// The session ended by itself (auto-logout, credential change, vault
      /// deleted): back to the login.
      /// </summary>
      SessionEnded,
   }

   /// <summary>
   /// One open vault as its host view sees it: the view model to show, when to
   /// close, and what to tear down. UI thread only. The view:
   /// <list type="bullet">
   /// <item>closes on <see cref="CloseRequested"/>, with everything opened over it
   /// (prompts, settings, QR codes), and as soon as it is shown when
   /// <see cref="IsCloseRequested"/> is already set;</item>
   /// <item>asks <see cref="OnClosing"/> before it closes for any reason; refused,
   /// it stays and calls <see cref="RequestCloseAsync"/> once its closing event
   /// has returned;</item>
   /// <item>calls <see cref="OnClosed"/> once closed, after dropping its own
   /// references to the view model.</item>
   /// </list>
   /// The session does not depend on the view for its end: it ends right after
   /// <see cref="CloseRequested"/> even when the view stays, and
   /// <see cref="ShellCoordinator"/> ends it when the view is gone without a word.
   /// </summary>
   internal sealed class VaultSurface : IDisposable
   {
      private readonly IDatabase _database;
      private readonly IShellNavigator _navigator;
      private readonly Func<bool> _isUpdateBusy;
      private bool _exitPromptRunning;
      private bool _closed;

      /// <summary>Opens the surface on the current session, whose database is <paramref name="database"/>.</summary>
      /// <param name="database">The logged in database.</param>
      /// <param name="navigator">Closes the other views of the session at teardown.</param>
      /// <param name="isUpdateBusy">Whether an offline leak filter update runs: closing then asks first.</param>
      public VaultSurface(IDatabase database, IShellNavigator navigator, Func<bool> isUpdateBusy)
      {
         _database = database ?? throw new ArgumentNullException(nameof(database));
         _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
         _isUpdateBusy = isUpdateBusy ?? throw new ArgumentNullException(nameof(isUpdateBusy));

         ViewModel = new UserServicesViewModel($"{database.User}");
         ViewModel.LogoutRequested += _viewModel_LogoutRequested;
         _database.DatabaseClosed += _database_DatabaseClosed;

         // DatabaseClosed is raised after the user is cleared: a session that
         // ended before the subscription is caught here. Nobody listens yet, so
         // the coordinator reads IsCloseRequested instead of showing the view.
         if (_database.User is null)
         {
            End = VaultEnd.SessionEnded;
            IsCloseRequested = true;
         }
      }

      public UserServicesViewModel ViewModel { get; }

      /// <summary>The view must close, or is closed: further requests are ignored.</summary>
      public bool IsCloseRequested { get; private set; }

      /// <summary>Why the view closes; <see cref="VaultEnd.Exit"/> until something decides otherwise.</summary>
      public VaultEnd End { get; private set; }

      /// <summary>
      /// The view must close now, and drop its references to the view model before
      /// it returns: the session ends right after, closed or not.
      /// </summary>
      public event EventHandler? CloseRequested;

      /// <summary>
      /// Whether the view may close. <see langword="false"/> while the vault saves, and
      /// while an offline leak filter update needs an answer first. Never closes nor
      /// shows anything: a view cannot be closed again, nor own a modal, from its
      /// closing event. Changes nothing either: the view may still stay open for its
      /// own reasons.
      /// </summary>
      public bool OnClosing()
         => !_exitPromptRunning && (IsCloseRequested || (!ViewModel.IsSaving && !_isUpdateBusy()));

      /// <summary>
      /// Asks whether to exit (<see cref="VaultExitPrompt"/>) and raises
      /// <see cref="CloseRequested"/> unless the user stays. A session that ends
      /// while the user is asked wins over the answer. Ignored while the vault saves, as
      /// <see cref="RequestLogout"/> is: the user would not learn that the save failed.
      /// </summary>
      public async Task RequestCloseAsync()
      {
         if (_isHeld)
         {
            return;
         }

         IDialogService dialogs = AppServices.Dialogs
            ?? throw new InvalidOperationException("No dialog service registered.");

         VaultExitDecision decision;
         _exitPromptRunning = true;
         try
         {
            decision = await VaultExitPrompt.ConfirmExitAsync(_database, dialogs, _isUpdateBusy).ConfigureAwait(true);
         }
         finally
         {
            // Also when the prompt failed.
            _endExitPrompt();
         }

         if (IsCloseRequested)
         {
            return;
         }

         // The answer may come before the posted end of the session.
         if (_database.User is null)
         {
            decision = VaultExitDecision.SessionEnded;
         }

         VaultEnd? end = decision switch
         {
            VaultExitDecision.Exit => VaultEnd.Exit,
            VaultExitDecision.ExitContinueUpdate => VaultEnd.ExitContinueUpdate,
            VaultExitDecision.ExitCancelUpdate => VaultEnd.ExitCancelUpdate,
            VaultExitDecision.SessionEnded => VaultEnd.SessionEnded,
            _ => null,
         };

         if (end is { } decided)
         {
            _requestClose(decided);
         }
      }

      /// <summary>
      /// Logs out. Ignored while the vault saves, while the exit prompt runs and
      /// once the view closes. A running offline leak filter update goes on.
      /// </summary>
      public void RequestLogout()
      {
         if (!_isHeld)
         {
            _requestClose(VaultEnd.Logout);
         }
      }

      /// <summary>
      /// Tears the vault down, once, however the view closed: the other views of
      /// the session, the view model, then the session. The view model goes first:
      /// ending the session applies the Windows language and theme, which must not
      /// reach a closing view. Nothing is deferred: whoever ends the session itself
      /// (credential change, background lock) applies them right after this returns.
      /// </summary>
      public void OnClosed()
      {
         if (_closed)
         {
            return;
         }

         _closed = true;
         IsCloseRequested = true;
         _database.DatabaseClosed -= _database_DatabaseClosed;
         ViewModel.LogoutRequested -= _viewModel_LogoutRequested;
         CloseRequested = null;

         try
         {
            _navigator.CloseSessionViews();
         }
         finally
         {
            _endSession();
         }
      }

      /// <summary>
      /// The host goes away: the view closes without a question, even while the
      /// exit prompt is up, and the session ends.
      /// </summary>
      public void Dispose()
      {
         if (_closed)
         {
            return;
         }

         _exitPromptRunning = false;
         _requestClose(End);
      }

      // The view cannot be asked to close now.
      private bool _isHeld => IsCloseRequested || _exitPromptRunning || ViewModel.IsSaving;

      private void _endSession()
      {
         try
         {
            ViewModel.Dispose();
         }
         finally
         {
            AppServices.Session.EndSession();
         }
      }

      private void _viewModel_LogoutRequested(object? sender, EventArgs e) => RequestLogout();

      // Core may raise this on its session timer thread: only post, never wait for
      // the UI thread here.
      private void _database_DatabaseClosed(object? sender, LogoutEventArgs e) => UiThread.Post(_onSessionEnded);

      private void _onSessionEnded()
      {
         if (IsCloseRequested)
         {
            return;
         }

         if (_exitPromptRunning)
         {
            // The prompt closes by itself; _endExitPrompt then closes the view.
            End = VaultEnd.SessionEnded;
            IsCloseRequested = true;
            return;
         }

         _requestClose(VaultEnd.SessionEnded);
      }

      // The session may have ended while the prompt was up: _onSessionEnded held
      // the close back until now.
      private void _endExitPrompt()
      {
         _exitPromptRunning = false;
         if (IsCloseRequested && !_closed)
         {
            _requestClose(End);
         }
      }

      // The state is set first: the view may close, and OnClosed run, inside the
      // event. A view that did not close loses its session, but can still read
      // what its view model holds: hence the contract to drop it.
      private void _requestClose(VaultEnd end)
      {
         End = end;
         IsCloseRequested = true;
         try
         {
            CloseRequested?.Invoke(this, EventArgs.Empty);
         }
         finally
         {
            OnClosed();
         }
      }
   }
}
