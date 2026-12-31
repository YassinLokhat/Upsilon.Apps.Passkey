using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>What <see cref="MauiProgram"/> and <see cref="App"/> need from the platform: here, that of Windows.</summary>
   internal static class HostPorts
   {
      /// <summary>Known without <see cref="CreatePaths"/>: the log comes first.</summary>
      public static string LogDirectory => DesktopAppPaths.UserLogDirectory;

      public static TimeProvider Time => TimeProvider.System;

      public static IHostCapabilities Capabilities => HostCapabilities.Desktop;

      /// <summary>None: Windows leaves the app on the desktop, for its user to see and to close.</summary>
      public static IAppLifecycle? Lifecycle => null;

      public static IAppPaths CreatePaths() => new DesktopAppPaths();
   }
}
