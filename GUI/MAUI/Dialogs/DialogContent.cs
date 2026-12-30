namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   /// <summary>What one dialog shows. <see cref="DialogHost"/> puts it over the rest, and takes it away.</summary>
   internal abstract class DialogContent : ContentView
   {
      /// <summary>
      /// Leaves a gap around the dialog. A view as large as the screen takes it off. The gap is not
      /// the margin of what is inside: MAUI counts it in its maximum size, and then cuts its text.
      /// </summary>
      protected DialogContent() => Padding = 24;

      /// <summary>The user leaves the dialog.</summary>
      public event EventHandler? Dismissed;

      /// <summary>It comes on screen: opened, or no longer covered by another dialog.</summary>
      public virtual void OnShown()
      {
      }

      /// <summary>
      /// The system's back button, while no other dialog is over this one. Leaves it, unless the view
      /// has a step of its own to go back to.
      /// </summary>
      public virtual void GoBack() => Dismiss();

      /// <summary>Leaves the dialog: its result is the one that its ViewModel has by then.</summary>
      protected void Dismiss() => Dismissed?.Invoke(this, EventArgs.Empty);
   }
}
