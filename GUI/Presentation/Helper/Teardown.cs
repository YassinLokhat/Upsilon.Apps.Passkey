namespace Upsilon.Apps.Passkey.GUI.Presentation.Helper
{
   /// <summary>Takes something down in steps that must all run.</summary>
   internal static class Teardown
   {
      /// <summary>
      /// Runs every step, in order, even after one failed: a view that does not
      /// close must not keep a session open. The failure is thrown once all steps
      /// ran, the last one when several failed.
      /// </summary>
      public static void RunAll(params ReadOnlySpan<Action> steps)
      {
         if (steps.IsEmpty)
         {
            return;
         }

         try
         {
            steps[0]();
         }
         finally
         {
            RunAll(steps[1..]);
         }
      }
   }
}
