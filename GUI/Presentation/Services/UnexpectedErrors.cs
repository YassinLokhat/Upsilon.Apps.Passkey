using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// What becomes of an error nobody expected, on a host whose process it would end
   /// (<see cref="AppServices.Errors"/>): it is logged, the user is told when they asked for what
   /// failed, and the app goes on. The session stays open: closing it would write the vault
   /// again, and its last changes are kept as they are made. One that keeps coming back, from a
   /// timer or a drawing for one, is neither logged nor told any more until it stops. UI thread
   /// only, except <see cref="Log"/>.
   /// </summary>
   internal sealed class UnexpectedErrors
   {
      private readonly Lock _gate = new();
      private readonly Dictionary<(string What, Type Kind), Burst> _logged = [];
      private readonly Burst _told = new();
      private bool _isTelling;

      /// <summary>Logs where <paramref name="exception"/> comes from, never its message.</summary>
      /// <param name="exception">What was thrown.</param>
      /// <param name="what">What failed: a fixed text.</param>
      /// <returns>Always <see langword="true"/>: made for a <c>catch … when</c>.</returns>
      public static bool Log(Exception exception, string what)
      {
         ArgumentNullException.ThrowIfNull(exception);

         switch (AppServices.Errors?._countTooMany(exception, what))
         {
            case null or 0:
               AppServices.Log.Error($"{what} failed: {ErrorText.TraceForLog(exception)}");
               break;

            case 1:
               AppServices.Log.Error($"{what} keeps failing: {ErrorText.ForLog(exception)}. Not logged any more until it stops.");
               break;
         }

         return true;
      }

      /// <summary>
      /// Tells the user that what they asked for failed. One message at a time: an error that
      /// comes meanwhile, from that message for one, is only logged. Never fails.
      /// </summary>
      public async Task TellAsync(Exception exception)
      {
         // Counted under a message too: closed, it would come back at once, and leave no way out.
         if (_told.CountTooMany() > 0 || _isTelling || AppServices.Dialogs is not { } dialogs)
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

      // Each kind of error on its own: a timer that fails at each tick does not hide what else fails.
      private int _countTooMany(Exception exception, string what)
      {
         lock (_gate)
         {
            (string, Type) key = (what, exception.GetType());
            if (!_logged.TryGetValue(key, out Burst? burst))
            {
               burst = new Burst();
               _logged.Add(key, burst);
            }

            return burst.CountTooMany();
         }
      }

      /// <summary>An error that keeps coming back: only the first ones are worth something.</summary>
      private sealed class Burst
      {
         private const int MAX_COUNT = 20;

         private static readonly TimeSpan _period = TimeSpan.FromSeconds(10);

         // When the last ones came, the oldest first.
         private readonly Queue<long> _last = new(MAX_COUNT);
         private int _tooMany;

         /// <summary>Counts one more.</summary>
         /// <returns>
         /// How many in a row came right after <see cref="MAX_COUNT"/> others; 0 for one that is worth
         /// something.
         /// </returns>
         public int CountTooMany()
         {
            TimeProvider time = AppServices.Time;
            bool isTooMany = _last.Count == MAX_COUNT && time.GetElapsedTime(_last.Dequeue()) < _period;
            _last.Enqueue(time.GetTimestamp());
            _tooMany = isTooMany ? _tooMany + 1 : 0;
            return _tooMany;
         }
      }
   }
}
