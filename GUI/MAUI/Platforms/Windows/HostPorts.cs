using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>What <see cref="MauiProgram"/> needs from the platform: here, that of Windows.</summary>
   internal static class HostPorts
   {
      /// <summary>Known without <see cref="CreatePaths"/>: the log comes first.</summary>
      public static string LogDirectory => DesktopAppPaths.UserLogDirectory;

      public static IHostCapabilities Capabilities => HostCapabilities.Desktop;

      public static IAppPaths CreatePaths() => new DesktopAppPaths();
   }
}
