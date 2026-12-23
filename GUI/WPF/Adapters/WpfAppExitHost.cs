using System.Windows;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;

namespace Upsilon.Apps.Passkey.GUI.WPF.Adapters
{
   /// <summary>
   /// The main view is the login window, already hidden when the vault has just
   /// closed. The app ends with its last window (default <see cref="ShutdownMode"/>).
   /// </summary>
   internal sealed class WpfAppExitHost(Window login) : IAppExitHost
   {
      private readonly Window _login = login ?? throw new ArgumentNullException(nameof(login));

      public void CloseOtherViews()
         => Application.Current.Windows
            .OfType<Window>()
            .Where(window => !ReferenceEquals(window, _login))
            .CloseAll();

      public void HideMainView() => _login.Hide();

      public void CloseMainView() => _login.Close();

      public void Shutdown()
      {
         if (Application.Current is { } application && !application.Dispatcher.HasShutdownStarted)
         {
            application.Shutdown();
         }
      }
   }
}
