using Upsilon.Apps.Passkey.GUI.MAUI.Adapters;
using Upsilon.Apps.Passkey.GUI.MAUI.Dialogs;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// The MAUI application. Until the desktop and phone shells exist, it opens one window
   /// on <see cref="TrialPage"/>.
   /// </summary>
   internal sealed partial class App : Application
   {
      private readonly MauiDialogService _dialogs = new(_createViews());

      /// <summary>Sets the ports that need the UI thread or the application, then starts the shared part.</summary>
      public App()
      {
         InitializeComponent();

         AppServices.Ui = new MauiUiDispatcher(Dispatcher);
         AppServices.Timers = new MauiUiTimerFactory(Dispatcher);
         AppServices.Launcher = new MauiLauncher();
         AppServices.Theme = new MauiThemePlatform(this);
         AppServices.Dialogs = _dialogs;
         AppServices.Lifecycle = HostPorts.Lifecycle;
         AppBootstrapper.Start();
      }

      protected override Window CreateWindow(IActivationState? activationState)
      {
         // Android can ask for a window again, the first one being lost. Only a window hears the
         // system change its theme: read again, for a change made in between.
         ((IApplication)this).ThemeChanged();

         TrialPage page = new();
         LastResort.Watch(page);
         Window window = new(page);
         _dialogs.Host = new DialogHost(window);
         return window;
      }

      // One entry for each view of the app: its ViewModel, and what shows it. Messages need none.
      private static ViewRegistry _createViews()
      {
         ViewRegistry views = new();
         views.Register<ShowQrCodeRequest, bool, QrCodeViewModel>(
            static request => Task.FromResult<QrCodeViewModel?>(new(request.Content, request.DelayMilliseconds)),
            static viewModel => new QrCodeContent(viewModel));
         _addTrialViews(views);
         return views;
      }

      static partial void _addTrialViews(ViewRegistry views);
   }
}
