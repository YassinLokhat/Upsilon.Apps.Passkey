using System.Diagnostics;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// What becomes of an error that nothing caught: logged, without its message, and the app goes on
   /// when the system lets it, like the WPF client. An error of a command, of an action posted from
   /// another thread or of a timer does not come here: it is caught, and logged, where these are run.
   /// </summary>
   internal static partial class LastResort
   {
      private static readonly HashSet<Page> _pages = [];

      /// <summary>
      /// Whether a page is on screen. Without one, the system ends the app after an error: going on
      /// would leave the user in front of an empty window, or of none.
      /// </summary>
      public static bool HasPage => _pages.Count > 0;

      /// <summary>
      /// Counts <paramref name="page"/> while it is on screen. Several can be for a moment: the next
      /// one may come before the last one has left.
      /// </summary>
      public static void Watch(Page page)
      {
         ArgumentNullException.ThrowIfNull(page);

         page.Loaded += static (sender, _) => _pages.Add((Page)sender!);
         page.Unloaded += static (sender, _) => _pages.Remove((Page)sender!);
      }

      /// <summary>Listens to the runtime and to the platform. Once, right after the log is set.</summary>
      public static void Install()
      {
         // Another thread, or the system's own code: the process ends whatever is done here.
         AppDomain.CurrentDomain.UnhandledException += static (_, e) =>
         {
            if (e.ExceptionObject is Exception exception)
            {
               _ = UnexpectedErrors.Log(exception, "The process");
            }
         };
         TaskScheduler.UnobservedTaskException += static (_, e) =>
         {
            _ = UnexpectedErrors.Log(e.Exception, "A task nobody waited for");
            e.SetObserved();
         };
         _installPlatform();
      }

      /// <summary>
      /// Ends the process at once, for a secret that cannot be taken off the screen. No crash is
      /// reported: a report could hold what is in memory. UI thread only.
      /// </summary>
      public static void End()
         => Teardown.RunAll(
            // Nothing would clear a copied secret after it.
            static () => AppServices.Clipboard?.ClearBeforeExit(),
            static () =>
            {
               using Process process = Process.GetCurrentProcess();
               process.Kill();
            });

      static partial void _installPlatform();
   }
}
