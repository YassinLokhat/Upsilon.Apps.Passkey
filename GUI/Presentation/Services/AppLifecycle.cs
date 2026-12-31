using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// <see cref="IAppLifecycle"/> for a system that starts and stops screens, not the app (the
   /// activities of Android): the host tells what happens to each of them. The app leaves when none is
   /// left, and comes back when one starts again, the same or another one. UI thread only.
   /// </summary>
   internal sealed class AppLifecycle : IAppLifecycle
   {
      private int _started;
      private bool _isAway;

      public event EventHandler? EnteredBackground;

      public event EventHandler? Resumed;

      public event EventHandler? FocusGained;

      /// <summary>A screen starts. The first one of the process comes back from nowhere: it raises nothing.</summary>
      public void Start()
      {
         _started++;
         if (_isAway)
         {
            _isAway = false;
            Resumed?.Invoke(this, EventArgs.Empty);
         }
      }

      /// <summary>A screen stops.</summary>
      /// <param name="isReplaced">
      /// The system starts another one in its place at once, for new settings (the size of the text):
      /// the user has not left.
      /// </param>
      public void Stop(bool isReplaced)
      {
         // Never below zero: a start that an error cut short would hide every later departure.
         _started = Math.Max(_started - 1, 0);
         if (_started == 0 && !isReplaced)
         {
            _isAway = true;
            EnteredBackground?.Invoke(this, EventArgs.Empty);
         }
      }

      /// <summary>One of the app's windows has the focus.</summary>
      public void GainFocus() => FocusGained?.Invoke(this, EventArgs.Empty);
   }
}
