using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Adapters
{
   /// <summary>Timers of the UI thread, over MAUI's.</summary>
   internal sealed class MauiUiTimerFactory(IDispatcher dispatcher) : IUiTimerFactory
   {
      public IUiTimer Create() => new MauiUiTimer(dispatcher.CreateTimer());

      private sealed class MauiUiTimer : IUiTimer
      {
         private readonly IDispatcherTimer _timer;

         public MauiUiTimer(IDispatcherTimer timer)
         {
            _timer = timer;
            _timer.Tick += _onTick;
         }

         public TimeSpan Interval
         {
            get => _timer.Interval;
            set => _timer.Interval = value;
         }

         public event EventHandler? Tick;

         public void Start() => _timer.Start();

         public void StopTimer() => _timer.Stop();

         public void Dispose() => _timer.Stop();

         // Android's timer posts its next tick after this one: an error that left it would stop
         // it for good, while it still says that it runs.
         private void _onTick(object? sender, EventArgs e)
         {
            try
            {
               Tick?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) when (UnexpectedErrors.Log(ex, "A timer"))
            {
               // Logged. The next tick comes.
            }
         }
      }
   }
}
