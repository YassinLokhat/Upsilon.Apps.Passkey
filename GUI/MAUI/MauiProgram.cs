using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Entry point shared by the Android and Windows hosts. Like WPF's <c>App.OnStartup</c>, it assigns
   /// the ports of the shared <see cref="AppServices"/> locator: there is no dependency-injection container.
   /// </summary>
   internal static class MauiProgram
   {
      public static MauiApp CreateMauiApp()
      {
         AppServices.Info = new AssemblyAppInfo(typeof(MauiProgram).Assembly);

         MauiAppBuilder builder = MauiApp.CreateBuilder();
         _ = builder.UseMauiApp(_ => new App());
         return builder.Build();
      }
   }
}
