using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Helper
{
   /// <summary>Takes something down in steps that must all run.</summary>
   internal static class Teardown
   {
      /// <summary>
      /// Runs every step, in order, even after one failed: a view that does not
      /// close must not keep a session open. The first failure is thrown once all
      /// steps ran; any later one is logged.
      /// </summary>
      public static void RunAll(params ReadOnlySpan<Action> steps) => _runAll(steps, failed: false);

      private static void _runAll(ReadOnlySpan<Action> steps, bool failed)
      {
         if (steps.IsEmpty)
         {
            return;
         }

         bool done = false;
         try
         {
            steps[0]();
            done = true;
         }
         catch (Exception ex) when (failed && _log(ex))
         {
            // Thrown from here, it would replace the first failure.
         }
         finally
         {
            _runAll(steps[1..], failed || !done);
         }
      }

      private static bool _log(Exception ex)
      {
         AppServices.Log.Error($"Another teardown step failed: {ErrorText.ForLog(ex)}");
         return true;
      }
   }
}
