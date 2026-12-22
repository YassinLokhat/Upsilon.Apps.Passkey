using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// Host views behind <see cref="AppExitCoordinator"/>: how the app leaves the
   /// screen and ends. Called on the UI thread, never from a view's closing event.
   /// </summary>
   internal interface IAppExitHost
   {
      /// <summary>
      /// Closes every view but the main one (the login), what a view owns before the
      /// view itself. One that fails to close must not keep the others open. Returns
      /// once each closed view let go of its ViewModel (<c>OnClosed</c>): the
      /// clipboard is cleared next, and an open generator must not copy after that.
      /// </summary>
      void CloseOtherViews();

      /// <summary>Hides the main view for good: a running update ends without a view.</summary>
      void HideMainView();

      /// <summary>
      /// Closes the main view, whose <see cref="AppExitCoordinator.OnMainClosing"/>
      /// now lets it: the app ends with its last view.
      /// </summary>
      void CloseMainView();

      /// <summary>Ends the app and its hidden main view. Does nothing when the app already ends.</summary>
      void Shutdown();
   }
}
