namespace UnitTests.Presentation.Fakes
{
   /// <param name="Left">What the device holds when the app is stopped.</param>
   /// <param name="Recovered">What it holds once the app has started again, without another stop.</param>
   /// <param name="LeftAgain">The states (<see cref="DeviceState.Key"/>) that another stop can leave during that start.</param>
   internal sealed record Stop(DeviceState Left, DeviceState Recovered, IReadOnlyList<string> LeftAgain);

   /// <summary>
   /// Kills the app at each of its calls to the user's folder, then each following start the
   /// same way, until no new state appears. What it returns is therefore every state the app
   /// can be left in, however many times in a row it is stopped.
   /// </summary>
   internal static class StopExplorer
   {
      /// <param name="start">What the device holds before the session.</param>
      /// <param name="session">Opens a vault, saves, closes.</param>
      /// <param name="recovery">The next start of the app.</param>
      public static async Task<IReadOnlyList<Stop>> RunAsync(DeviceState start, Func<FolderHost, Task> session, Func<FolderHost, Task> recovery)
      {
         List<Stop> stops = [];
         HashSet<string> seen = [];
         Queue<DeviceState> left = [];

         async Task<IReadOnlyList<string>> KillEverywhereAsync(DeviceState from, Func<FolderHost, Task> run, int calls)
         {
            List<string> states = [];
            foreach (int call in Enumerable.Range(1, calls))
            {
               foreach (KillMoment moment in Enum.GetValues<KillMoment>())
               {
                  using FolderHost host = new(from);
                  host.Folders.KillAt = (call, moment);
                  try
                  {
                     await run(host);
                  }
                  catch (ProcessKilledException)
                  {
                     // Expected: what matters is what it leaves.
                  }

                  DeviceState state = host.State;
                  states.Add(state.Key);
                  if (seen.Add(state.Key))
                  {
                     left.Enqueue(state);
                  }
               }
            }

            return states;
         }

         using (FolderHost host = new(start))
         {
            await session(host);
            _ = await KillEverywhereAsync(start, session, host.Folders.Calls.Count);
         }

         while (left.TryDequeue(out DeviceState? stopped))
         {
            using FolderHost host = new(stopped);
            await recovery(host);
            stops.Add(new Stop(stopped, host.State, await KillEverywhereAsync(stopped, recovery, host.Folders.Calls.Count)));
         }

         return stops;
      }
   }
}
