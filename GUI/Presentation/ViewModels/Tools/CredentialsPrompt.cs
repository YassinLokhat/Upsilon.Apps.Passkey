using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools
{
   /// <summary>
   /// Asks the user to type credentials again. Only what is typed answers: a host that shows
   /// nothing, or that answers by itself, confirms nothing.
   /// </summary>
   internal static class CredentialsPrompt
   {
      /// <summary>
      /// Asks for <paramref name="credentials"/>, the username then each passkey. While the
      /// question is up, only their digests are kept.
      /// </summary>
      /// <param name="database">
      /// The vault they are about, <c>null</c> for a new user. Once it closes, the question is
      /// given up.
      /// </param>
      /// <param name="credentials">What must be typed, in this order.</param>
      /// <param name="isNew">Whether they were just chosen, or are those of the open vault.</param>
      /// <returns><see langword="true"/> once all were typed, if the vault is still open.</returns>
      public static Task<bool> ConfirmAsync(IDatabase? database, IEnumerable<string> credentials, bool isNew)
         => _askAsync(database, new CredentialsConfirmationViewModel(credentials, isNew));

      private static async Task<bool> _askAsync(IDatabase? database, CredentialsConfirmationViewModel question)
      {
         IDialogService dialogs = AppServices.Dialogs ?? throw new InvalidOperationException("No dialog service registered.");
         using SessionScope? session = database is null ? null : SessionScope.For(database);
         CancellationToken ended = session?.Token ?? CancellationToken.None;
         try
         {
            // Not waited for once the vault closed, even if the host leaves the question up. A host
            // that blocks (a modal window) only returns once it closed it, and is refused then.
            _ = await dialogs.ShowAsync(new ConfirmCredentialsRequest(question), ended).WaitAsync(ended).ConfigureAwait(true);
            return question.Result && session is not { HasEnded: true };
         }
         catch (OperationCanceledException) when (ended.IsCancellationRequested)
         {
            return false;
         }
         finally
         {
            // What is typed from now on matches nothing.
            question.OnClosed();
         }
      }
   }
}
