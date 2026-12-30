using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>What <see cref="MauiProgram"/> needs from the platform: here, Android's.</summary>
   internal static class HostPorts
   {
      /// <summary>Known without <see cref="CreatePaths"/>: the log comes first.</summary>
      public static string LogDirectory => AndroidAppPaths.UserLogDirectory;

      public static IHostCapabilities Capabilities => HostCapabilities.Mobile;

      public static IAppPaths CreatePaths() => new AndroidAppPaths();
   }
}
