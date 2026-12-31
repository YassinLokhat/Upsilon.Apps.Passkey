namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// When the app leaves the screen and comes back, on hosts where the system can hide,
   /// suspend or kill it (mobile). Raised on the UI thread, for
   /// <see cref="Services.AppBackground"/> alone: others listen to that one.
   /// </summary>
   internal interface IAppLifecycle
   {
      /// <summary>
      /// Nothing of the app is visible any more. Raised inside the system's own callback:
      /// the process is not killed before the handlers return.
      /// </summary>
      event EventHandler? EnteredBackground;

      /// <summary>
      /// The app is about to be visible again: before its first frame, and before the host hands
      /// over the result of a system picker, which Android can give it earlier.
      /// </summary>
      event EventHandler? Resumed;

      /// <summary>
      /// The app has the focus, each time the window of a page or of the dialogs gets it. Android lets
      /// an app read the clipboard only then.
      /// </summary>
      event EventHandler? FocusGained;
   }
}
