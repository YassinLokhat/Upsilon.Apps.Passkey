using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   /// <summary>What becomes of the window the user asked to close: the vault's, or the login's.</summary>
   internal enum VaultExitDecision
   {
      /// <summary>Keep the window open.</summary>
      Stay,

      /// <summary>Exit: no offline leak filter update needs an answer.</summary>
      Exit,

      /// <summary>Exit and let the running offline leak filter update finish.</summary>
      ExitContinueUpdate,

      /// <summary>Exit and cancel the running offline leak filter update.</summary>
      ExitCancelUpdate,

      /// <summary>
      /// The session ended (auto-logout, vault deleted) before or while the
      /// user was asked: return to the login window, whatever the answer.
      /// </summary>
      SessionEnded,
   }

   /// <summary>
   /// Asks whether to exit while the offline leak filter update runs, from the
   /// vault (<see cref="ConfirmExitAsync"/>) or from the login, with no session
   /// (<see cref="ConfirmAppExitAsync"/>). The vault's prompt is cancelled when
   /// the database closes meanwhile, so an answer never keeps the vault window
   /// open without a session.
   /// </summary>
   internal static class VaultExitPrompt
   {
      /// <summary>
      /// Shows the exit prompt when <paramref name="isUpdateBusy"/> reports a
      /// running update and returns what the window must do.
      /// </summary>
      /// <param name="database">The database the vault window shows.</param>
      /// <param name="dialogs">Shows the prompt; it must honour the cancellation token.</param>
      /// <param name="isUpdateBusy">Whether the offline leak filter update still runs.</param>
      public static async Task<VaultExitDecision> ConfirmExitAsync(IDatabase? database, IDialogService dialogs, Func<bool> isUpdateBusy)
      {
         ArgumentNullException.ThrowIfNull(dialogs);
         ArgumentNullException.ThrowIfNull(isUpdateBusy);

         if (database?.User is null)
         {
            return VaultExitDecision.SessionEnded;
         }

         if (!isUpdateBusy())
         {
            return VaultExitDecision.Exit;
         }

         DialogResult answer;

         using (CancellationTokenSource sessionEnded = new())
         {
            // Raised on the closing thread (the session timer on auto-logout);
            // an invocation already under way can outlive the subscription.
            void onDatabaseClosed(object? sender, LogoutEventArgs e)
            {
               try
               {
                  sessionEnded.Cancel();
               }
               catch (ObjectDisposedException)
               {
                  // The prompt is over: the answer was checked against the user.
               }
            }

            database.DatabaseClosed += onDatabaseClosed;

            try
            {
               // DatabaseClosed is raised after the user is cleared: a close
               // that happened before the subscription is caught here.
               if (database.User is null)
               {
                  return VaultExitDecision.SessionEnded;
               }

               answer = await _askAsync(dialogs, sessionEnded.Token).ConfigureAwait(true);
            }
            finally
            {
               database.DatabaseClosed -= onDatabaseClosed;
            }

            if (sessionEnded.IsCancellationRequested)
            {
               return VaultExitDecision.SessionEnded;
            }
         }

         return database.User is null ? VaultExitDecision.SessionEnded : _decide(answer, isUpdateBusy);
      }

      /// <summary>
      /// The same question once no vault is open (<see cref="AppExitCoordinator"/>):
      /// never answers <see cref="VaultExitDecision.SessionEnded"/>.
      /// </summary>
      /// <param name="dialogs">Shows the prompt.</param>
      /// <param name="isUpdateBusy">Whether the offline leak filter update still runs.</param>
      public static async Task<VaultExitDecision> ConfirmAppExitAsync(IDialogService dialogs, Func<bool> isUpdateBusy)
      {
         ArgumentNullException.ThrowIfNull(dialogs);
         ArgumentNullException.ThrowIfNull(isUpdateBusy);

         return isUpdateBusy()
            ? _decide(await _askAsync(dialogs, CancellationToken.None).ConfigureAwait(true), isUpdateBusy)
            : VaultExitDecision.Exit;
      }

      private static Task<DialogResult> _askAsync(IDialogService dialogs, CancellationToken cancellationToken)
         => dialogs.ConfirmAsync(
            Strings.Msg_OfflineLeakUpdateExitPrompt,
            Strings.Title_OfflineLeakUpdateInProgress,
            DialogButtons.YesNoCancel,
            DialogIcon.Question,
            cancellationToken);

      private static VaultExitDecision _decide(DialogResult answer, Func<bool> isUpdateBusy)
      {
         if (answer is not (DialogResult.Yes or DialogResult.No))
         {
            return VaultExitDecision.Stay;
         }

         // The update may have finished while the user was asked: nothing is
         // left to continue or cancel.
         if (!isUpdateBusy())
         {
            return VaultExitDecision.Exit;
         }

         return answer == DialogResult.Yes
            ? VaultExitDecision.ExitContinueUpdate
            : VaultExitDecision.ExitCancelUpdate;
      }
   }
}
