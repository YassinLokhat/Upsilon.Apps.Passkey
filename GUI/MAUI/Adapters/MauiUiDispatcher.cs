using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Adapters
{
   /// <summary>
   /// The UI thread through MAUI's own dispatcher, taken where the app starts: unlike
   /// <see cref="MainThread"/>, it needs no window on Windows.
   /// </summary>
   internal sealed class MauiUiDispatcher(IDispatcher dispatcher) : IUiDispatcher
   {
      public bool CheckAccess() => !dispatcher.IsDispatchRequired;

      public void Post(Action action)
      {
         ArgumentNullException.ThrowIfNull(action);
         if (CheckAccess())
         {
            action();
            return;
         }

         _ = dispatcher.Dispatch(() => _run(action));
      }

      public void Send(Action action)
      {
         ArgumentNullException.ThrowIfNull(action);
         _ = Send(() =>
         {
            action();
            return true;
         });
      }

      public T Send<T>(Func<T> func)
      {
         ArgumentNullException.ThrowIfNull(func);
         if (CheckAccess())
         {
            return func();
         }

         // A task keeps the error for this thread, and lets it go on only once the function has
         // ended, its "finally" blocks included.
         Task<T> call = new(func);

         // A UI thread that is going away takes nothing more: waiting for it would never end.
         if (!dispatcher.Dispatch(() => call.RunSynchronously(TaskScheduler.Default)))
         {
            throw new InvalidOperationException("The UI thread has ended.");
         }

         // Only from here on: .NET refuses to dispose of a task that has not ended.
         using (call)
         {
            return call.GetAwaiter().GetResult();
         }
      }

      // Nobody waits for it: an error that leaves it would end an Android process.
      private static void _run(Action action)
      {
         try
         {
            action();
         }
         catch (Exception ex) when (UnexpectedErrors.Log(ex, "A posted action"))
         {
            // Logged. The user asked for nothing here.
         }
      }
   }
}
