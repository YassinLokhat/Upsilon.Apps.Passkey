using System.Diagnostics;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Entry point shared by the Android and Windows hosts. Like WPF's <c>App.OnStartup</c>, it assigns
   /// the ports of the shared <see cref="AppServices"/> locator: there is no dependency-injection container.
   /// </summary>
   internal static class MauiProgram
   {
      /// <summary>
      /// Sets what needs neither the UI thread nor an <see cref="Application"/>, in this order: whatever
      /// fails after the log leaves a trace in it. <see cref="App"/> sets the rest.
      /// </summary>
      public static MauiApp CreateMauiApp()
      {
         // Before anything else: what Core and Utils trace, names of files included, would go to
         // Android's system log, in Release builds too. Nothing here writes to Console either.
         Trace.Listeners.Clear();

         AppServices.Log = new TraceFileAppLog(HostPorts.LogDirectory);
         AppServices.Log.Info($"Application starting (PID {Environment.ProcessId}).");
         AppServices.Time = HostPorts.Time;
         LastResort.Install();
         AppServices.Errors = new UnexpectedErrors();
         AppServices.Info = new AssemblyAppInfo(typeof(MauiProgram).Assembly);
         AppServices.Capabilities = HostPorts.Capabilities;
         AppServices.Paths = HostPorts.CreatePaths();

         MauiAppBuilder builder = MauiApp.CreateBuilder();
         _ = builder.UseMauiApp(_ => new App());
         return builder.Build();
      }
   }
}
