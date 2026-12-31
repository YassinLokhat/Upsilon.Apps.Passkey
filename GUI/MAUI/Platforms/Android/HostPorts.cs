using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>What <see cref="MauiProgram"/> and <see cref="App"/> need from the platform: here, Android's.</summary>
   internal static class HostPorts
   {
      /// <summary>Known without <see cref="CreatePaths"/>: the log comes first.</summary>
      public static string LogDirectory => AndroidAppPaths.UserLogDirectory;

      public static TimeProvider Time { get; } = new AndroidClock();

      public static IHostCapabilities Capabilities => HostCapabilities.Mobile;

      /// <summary>What <see cref="MainActivity"/> and <see cref="WindowGuard"/> tell.</summary>
      public static AppLifecycle Lifecycle { get; } = new();

      public static IAppPaths CreatePaths() => new AndroidAppPaths();
   }
}
