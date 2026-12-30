using Upsilon.Apps.Passkey.GUI.MAUI.Adapters;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// The MAUI application. Until the desktop and phone shells exist, it opens one window
   /// on <see cref="PlaceholderPage"/>.
   /// </summary>
   internal sealed partial class App : Application
   {
      /// <summary>Sets the ports that need the UI thread or the application, then starts the shared part.</summary>
      public App()
      {
         InitializeComponent();

         AppServices.Ui = new MauiUiDispatcher(Dispatcher);
         AppServices.Timers = new MauiUiTimerFactory(Dispatcher);
         AppServices.Launcher = new MauiLauncher();
         AppServices.Theme = new MauiThemePlatform(this);
         AppBootstrapper.Start();
      }

      protected override Window CreateWindow(IActivationState? activationState)
      {
         // Android can ask for a window again, the first one being lost. Only a window hears the
         // system change its theme: read again, for a change made in between.
         ((IApplication)this).ThemeChanged();

         PlaceholderPage page = new();
         LastResort.Watch(page);
         return new Window(page);
      }
   }
}
