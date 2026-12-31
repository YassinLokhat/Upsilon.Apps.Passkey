namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// The view of one dialog, on a host whose views do not block the UI thread:
   /// <see cref="Services.DialogRunner"/> shows and closes it. UI thread only.
   /// </summary>
   internal interface IDialogHostView
   {
      /// <summary>
      /// The dialog is over, and not because <see cref="Close"/> was called: the user leaves it, its
      /// window is lost, or it could not be shown.
      /// </summary>
      event EventHandler? Closed;

      /// <summary>
      /// Puts the view over the others. Does not wait for the screen: a failure that comes later is
      /// told by <see cref="Closed"/>.
      /// </summary>
      void Show();

      /// <summary>
      /// Takes the view away before it returns, whether others are over it or not. Called once,
      /// however the dialog ended, <see cref="Closed"/> included, and never while
      /// <see cref="Show"/> runs nor after it threw.
      /// </summary>
      void Close();
   }
}
