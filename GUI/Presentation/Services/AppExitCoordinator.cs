using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>How far the app is on its way out.</summary>
   internal enum AppExitPhase
   {
      /// <summary>Nobody asked to exit, or the user chose to stay.</summary>
      Running,

      /// <summary>The user is asked what becomes of the running offline leak filter update.</summary>
      Prompting,

      /// <summary>No view is left on screen: the app ends with the update.</summary>
      ContinuingInBackground,

      /// <summary>The main view closes, and the app ends with it.</summary>
      Exiting,
   }

   /// <summary>
   /// The way out of the app, from the login or once the vault closed: asks what
   /// becomes of a running offline leak filter update, then closes the views and
   /// ends the session at once, even when the update goes on without a view. Owned
   /// by the host's main view, the login. UI thread only. The main view:
   /// <list type="bullet">
   /// <item>asks <see cref="OnMainClosing"/> before it closes for any reason;
   /// refused, it stays and calls <see cref="RequestExitAsync"/> once its closing
   /// event has returned;</item>
   /// <item>hands <see cref="ExitAfterVault"/> what the vault ended with;</item>
   /// <item>neither shows again, takes the focus nor reports a failure while
   /// <see cref="IsLeaving"/>;</item>
   /// <item>disposes this once it closed.</item>
   /// </list>
   /// The normal end of the process, by an exit or a system sign-out, is
   /// <see cref="OnProcessExit"/>; a crash or a kill runs nothing.
   /// </summary>
   internal sealed class AppExitCoordinator : IDisposable
   {
      private static readonly TimeSpan _continuedUpdateWait = TimeSpan.FromSeconds(30);
      private static readonly TimeSpan _cancelledUpdateWait = TimeSpan.FromSeconds(15);

      private readonly IAppExitHost _host;
      private readonly LoginViewModel _login;
      private readonly IOfflineLeakFilterJob _job;
      private bool _shutdownPosted;
      private bool _disposed;

      /// <summary>Creates the coordinator of one main view.</summary>
      /// <param name="host">The host's views.</param>
      /// <param name="login">The login of the main view: an exit closes the vault it half opened.</param>
      /// <param name="job">
      /// The offline leak filter update; defaults to
      /// <see cref="AppServices.OfflineLeakFilterUpdate"/>.
      /// </param>
      public AppExitCoordinator(IAppExitHost host, LoginViewModel login, IOfflineLeakFilterJob? job = null)
      {
         _host = host ?? throw new ArgumentNullException(nameof(host));
         _login = login ?? throw new ArgumentNullException(nameof(login));
         _job = job ?? AppServices.OfflineLeakFilterUpdate;

         // Without a dispatcher, the end of the update would shut the app down from its own thread.
         if (AppServices.Ui is null)
         {
            throw new InvalidOperationException("No UI dispatcher registered.");
         }
      }

      public AppExitPhase Phase { get; private set; }

      /// <summary>The exit is decided: no view may come back.</summary>
      public bool IsLeaving => Phase is AppExitPhase.ContinuingInBackground or AppExitPhase.Exiting;

      /// <summary>
      /// Whether the main view may close. <see langword="false"/> while a running
      /// update needs an answer first, or finishes without a view. Never closes nor
      /// shows anything: a view cannot be closed again, nor own a modal, from its
      /// closing event. Changes nothing either: the view may still stay open for its
      /// own reasons.
      /// </summary>
      public bool OnMainClosing() => Phase switch
      {
         AppExitPhase.Exiting => true,
         AppExitPhase.Prompting => false,
         _ => !_job.IsBusy,
      };

      /// <summary>
      /// Asks whether to exit (<see cref="VaultExitPrompt.ConfirmAppExitAsync"/>) and
      /// leaves unless the user stays. Does nothing when the user is already asked,
      /// once the app leaves, or once this is disposed: the system can close the main
      /// view without its consent (Windows signs out) and leave this call queued.
      /// </summary>
      public async Task RequestExitAsync()
      {
         if (_disposed || Phase != AppExitPhase.Running)
         {
            return;
         }

         IDialogService dialogs = AppServices.Dialogs
            ?? throw new InvalidOperationException("No dialog service registered.");

         VaultExitDecision decision;
         Phase = AppExitPhase.Prompting;
         try
         {
            decision = await VaultExitPrompt.ConfirmAppExitAsync(dialogs, () => _job.IsBusy).ConfigureAwait(true);
         }
         finally
         {
            // Also when the prompt failed: the next close asks again.
            _endPrompt();
         }

         _leave(decision);
      }

      /// <summary>
      /// Leaves once the vault closed, unless it returns to the login. Asks nothing:
      /// the vault already did when an update was running. One it did not know of
      /// (<see cref="VaultEnd.Exit"/>) is cancelled with the process.
      /// </summary>
      public void ExitAfterVault(VaultEnd end) => _leave(end switch
      {
         VaultEnd.Exit => VaultExitDecision.Exit,
         VaultEnd.ExitContinueUpdate => VaultExitDecision.ExitContinueUpdate,
         VaultEnd.ExitCancelUpdate => VaultExitDecision.ExitCancelUpdate,
         _ => VaultExitDecision.Stay,
      });

      /// <summary>
      /// The process ends, by an exit or a system sign-out: closes what is still open
      /// and clears a copy that waits for its auto-clear, then waits for the update,
      /// which it cancels unless the user let it finish. Secrets first: the wait can
      /// be long, and the system may not let it run to its end. A clear refused so far
      /// is tried one last time at the very end, wait or not.
      /// </summary>
      public static void OnProcessExit(IOfflineLeakFilterJob job)
      {
         ArgumentNullException.ThrowIfNull(job);

         Teardown.RunAll(
            _endSession,
            _clearClipboard,
            () => _waitForUpdate(job),
            static () => AppServices.Clipboard?.ClearBeforeExit());
      }

      /// <summary>The main view closed: an answer or an update that ends later changes nothing.</summary>
      public void Dispose()
      {
         _disposed = true;
         _job.BusyChanged -= _job_BusyChanged;
      }

      // A vault opened over the prompt may have decided meanwhile: that stands.
      private void _endPrompt()
      {
         if (Phase == AppExitPhase.Prompting)
         {
            Phase = AppExitPhase.Running;
         }
      }

      private void _leave(VaultExitDecision decision)
      {
         if (_disposed
            || IsLeaving
            || decision is VaultExitDecision.Stay or VaultExitDecision.SessionEnded)
         {
            return;
         }

         // An update that just ended leaves nothing to wait for: a plain exit then.
         bool continues = decision == VaultExitDecision.ExitContinueUpdate && _job.IsBusy;
         _job.ContinueThroughExit = continues;
         Phase = continues ? AppExitPhase.ContinuingInBackground : AppExitPhase.Exiting;

         // Nothing is awaited from here on: no session outlives the last view, nor does
         // a copy that waits for its auto-clear, unless the clipboard refuses the clear.
         // The views go first, so that an open generator drops the copy it has not made
         // yet.
         Teardown.RunAll(
            () =>
            {
               if (decision == VaultExitDecision.ExitCancelUpdate)
               {
                  _job.Cancel();
               }
            },
            _host.CloseOtherViews,
            _login.Reset,
            _endSession,
            _clearClipboard,
            continues ? _continueInBackground : _host.CloseMainView);
      }

      private void _continueInBackground()
      {
         _job.BusyChanged += _job_BusyChanged;
         try
         {
            _host.HideMainView();
            AppServices.Log.Info("Offline leak filter: continuing update in background after UI close.");
         }
         finally
         {
            // The update may have ended before the subscription.
            _shutdownOnceIdle();
         }
      }

      private void _job_BusyChanged(object? sender, EventArgs e) => _shutdownOnceIdle();

      // On the update's thread, or on the UI thread when the update ended first.
      private void _shutdownOnceIdle()
      {
         if (!_job.IsBusy && !Interlocked.Exchange(ref _shutdownPosted, true))
         {
            UiThread.Post(_host.Shutdown);
         }
      }

      private static void _endSession() => AppServices.Session.EndSession();

      // The end of a session clears it too. Not left to that: a password the
      // generator copied at the login belongs to no session.
      private static void _clearClipboard() => AppServices.Clipboard?.ClearIfStillOwned();

      private static void _waitForUpdate(IOfflineLeakFilterJob job)
      {
         if (job.ContinueThroughExit)
         {
            if (!job.WaitUntilIdle(_continuedUpdateWait))
            {
               AppServices.Log.Warn("Offline leak filter: still busy after background-continue exit wait.");
            }
         }
         else if (!job.WaitForIdle(_cancelledUpdateWait))
         {
            AppServices.Log.Warn("Offline leak filter: still busy after exit cancel timeout.");
         }
      }
   }
}
