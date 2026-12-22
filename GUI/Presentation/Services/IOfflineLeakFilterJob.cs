namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// The offline leak filter build or update, as the exit of the app sees it
   /// (<see cref="AppExitCoordinator"/>).
   /// </summary>
   internal interface IOfflineLeakFilterJob
   {
      /// <summary>Whether a build or an update runs.</summary>
      bool IsBusy { get; }

      /// <summary>Raised after <see cref="IsBusy"/> changed, on any thread.</summary>
      event EventHandler? BusyChanged;

      /// <summary>
      /// The user let the running update finish: the end of the process waits for it
      /// instead of cancelling it.
      /// </summary>
      bool ContinueThroughExit { get; set; }

      /// <summary>Cancels the run, if any, without waiting for its end.</summary>
      void Cancel();

      /// <summary>Blocks until the run ended. <see langword="false"/> when it still runs after <paramref name="timeout"/>.</summary>
      bool WaitUntilIdle(TimeSpan timeout);

      /// <summary><see cref="Cancel"/>, then <see cref="WaitUntilIdle"/>.</summary>
      bool WaitForIdle(TimeSpan timeout);
   }
}
