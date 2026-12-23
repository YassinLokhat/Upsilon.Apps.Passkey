using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>
   /// Host views that log what the exit does to them. As a window does, the main
   /// view asks <see cref="Exit"/> before it closes, and stays when refused.
   /// </summary>
   internal sealed class FakeAppExitHost : IAppExitHost
   {
      public const string OtherViewsClosed = "other views closed";
      public const string MainViewHidden = "main view hidden";
      public const string MainViewClosed = "main view closed";
      public const string ShutDown = "shut down";

      public List<string> Log { get; } = [];

      /// <summary>The coordinator of the main view.</summary>
      public AppExitCoordinator Exit { get; set; } = null!;

      /// <summary>Runs inside <see cref="CloseOtherViews"/>.</summary>
      public Action? ClosingOtherViews { get; set; }

      /// <summary>Runs once the main view is hidden or closed, before the call returns.</summary>
      public Action? MainViewGone { get; set; }

      public void CloseOtherViews()
      {
         Log.Add(OtherViewsClosed);
         ClosingOtherViews?.Invoke();
      }

      public void HideMainView()
      {
         Log.Add(MainViewHidden);
         MainViewGone?.Invoke();
      }

      public void CloseMainView() => _ = _close();

      public void Shutdown() => Log.Add(ShutDown);

      /// <summary>The user closes the main view: its closing event, then the exit prompt when that was refused.</summary>
      public Task CloseMainViewByUserAsync() => _close() ? Task.CompletedTask : Exit.RequestExitAsync();

      private bool _close()
      {
         if (!Exit.OnMainClosing())
         {
            return false;
         }

         Log.Add(MainViewClosed);
         MainViewGone?.Invoke();
         return true;
      }
   }

   /// <summary>An offline leak filter update that runs until <see cref="Finish"/>, cancelled or not.</summary>
   internal sealed class FakeOfflineLeakFilterJob : IOfflineLeakFilterJob
   {
      public event EventHandler? BusyChanged;

      public bool IsBusy { get; private set; } = true;

      public bool ContinueThroughExit { get; set; }

      public int CancelCount { get; private set; }

      /// <summary>How long the last wait would have lasted at most.</summary>
      public TimeSpan? LastTimeout { get; private set; }

      /// <summary>Runs inside a wait, while the calling thread would be blocked.</summary>
      public Action? Waiting { get; set; }

      /// <summary>Runs inside <see cref="Cancel"/>, once counted.</summary>
      public Action? Cancelling { get; set; }

      public void Cancel()
      {
         CancelCount++;
         Cancelling?.Invoke();
      }

      public bool WaitUntilIdle(TimeSpan timeout)
      {
         LastTimeout = timeout;
         Waiting?.Invoke();
         return !IsBusy;
      }

      public bool WaitForIdle(TimeSpan timeout)
      {
         Cancel();
         return WaitUntilIdle(timeout);
      }

      /// <summary>The update ends, on the calling thread.</summary>
      public void Finish()
      {
         IsBusy = false;
         RaiseBusyChanged();
      }

      public void RaiseBusyChanged() => BusyChanged?.Invoke(this, EventArgs.Empty);
   }
}
