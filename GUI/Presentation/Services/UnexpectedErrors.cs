using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// What becomes of an error nobody expected, on a host whose process it would end
   /// (<see cref="AppServices.Errors"/>): it is logged, the user is told when they asked for what
   /// failed, and the app goes on. The session stays open: closing it would write the vault
   /// again, and its last changes are kept as they are made. UI thread only, except
   /// <see cref="Log"/>.
   /// </summary>
   internal sealed class UnexpectedErrors
   {
      private bool _isTelling;

      /// <summary>Logs where <paramref name="exception"/> comes from, never its message.</summary>
      /// <param name="exception">What was thrown.</param>
      /// <param name="what">What failed: a fixed text.</param>
      /// <returns>Always <see langword="true"/>: made for a <c>catch … when</c>.</returns>
      public static bool Log(Exception exception, string what)
      {
         AppServices.Log.Error($"{what} failed: {ErrorText.TraceForLog(exception)}");
         return true;
      }

      /// <summary>
      /// Tells the user that what they asked for failed. One message at a time: an error that
      /// comes meanwhile, from that message for one, is only logged. Never fails.
      /// </summary>
      public async Task TellAsync(Exception exception)
      {
         if (_isTelling || AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         _isTelling = true;
         try
         {
            // Nothing can be saved any more in a replaced file: that text says what to do.
            string text = exception is ExternalVaultReplacedException ? Strings.Msg_VaultReplacedExternally : Strings.Msg_UnexpectedError;
            await dialogs.ErrorAsync(text, Strings.Title_Error).ConfigureAwait(true);
         }
         catch (Exception ex) when (Log(ex, "Telling an error"))
         {
            // Nothing else can tell it.
         }
         finally
         {
            _isTelling = false;
         }
      }
   }
}
