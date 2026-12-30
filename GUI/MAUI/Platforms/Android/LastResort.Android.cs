using Android.OS;
using Android.Runtime;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   internal static partial class LastResort
   {
      static partial void _installPlatform()
      {
         // Not handled, it ends the process, once Android has written it with its message in the
         // system's log: a click handler or an "async void" that fails is enough.
         AndroidEnvironment.UnhandledExceptionRaiser += static (_, e)
            => e.Handled = UnexpectedErrors.Log(e.Exception, "The UI thread") && HasPage;

         // On another thread, .NET would write it there too before it ends the process: ended here,
         // once logged, it has no time to. On the UI thread, Android has already written it: left to
         // it, since it tells the user of an app that keeps failing.
         AppDomain.CurrentDomain.UnhandledException += static (_, _) =>
         {
            if (!MainThread.IsMainThread)
            {
               Process.KillProcess(Process.MyPid());
            }
         };
      }
   }
}
