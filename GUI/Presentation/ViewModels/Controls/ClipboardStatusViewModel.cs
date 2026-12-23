using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Controls
{
   /// <summary>
   /// The "Copied. Clears in N s…" strip: shown while a copy waits for its auto-clear,
   /// with a countdown refreshed four times a second, then for as long as the
   /// clipboard refuses the clear, with that reason. The view only animates it.
   /// </summary>
   internal sealed class ClipboardStatusViewModel : ObservableObject
   {
      private static readonly TimeSpan _refreshInterval = TimeSpan.FromMilliseconds(250);

      private readonly TimeProvider _time;
      private IClipboardService? _clipboard;
      private IUiTimer? _timer;

      // The copy the strip shows, by its due time (another one is a new copy).
      private DateTimeOffset? _shownDueUtc;

      /// <summary>Creates the strip; <see cref="Start"/> shows it.</summary>
      /// <param name="time">The clock of the countdown; defaults to the system's.</param>
      public ClipboardStatusViewModel(TimeProvider? time = null)
      {
         _time = time ?? TimeProvider.System;
         ClearCommand = new RelayCommand(() => _clipboard?.ClearIfStillOwned());
      }

      /// <summary>Raised when a new copy starts a countdown (the view restarts its motion).</summary>
      public event EventHandler? CountdownStarted;

      /// <summary>"Clear now".</summary>
      public ICommand ClearCommand { get; }

      /// <summary>Whether a copy waits for its clear, refused or not.</summary>
      public bool IsActive
      {
         get;
         private set => SetProperty(ref field, value);
      }

      public string Text
      {
         get;
         private set => SetProperty(ref field, value);
      } = string.Empty;

      /// <summary>Time left until the clear, when <see cref="IsActive"/>.</summary>
      public TimeSpan Remaining { get; private set; }

      /// <summary>Starts following <see cref="AppServices.Clipboard"/> (view loaded).</summary>
      public void Start()
      {
         Stop();

         _clipboard = AppServices.Clipboard;
         _clipboard?.PendingClearChanged += _clipboard_PendingClearChanged;
         _refresh();
      }

      /// <summary>Stops following the clipboard (view unloaded).</summary>
      public void Stop()
      {
         _clipboard?.PendingClearChanged -= _clipboard_PendingClearChanged;
         _clipboard = null;
         _stopTimer();
      }

      private void _refresh()
      {
         if (_clipboard?.PendingClear is not { } pending)
         {
            _stopTimer();
            _shownDueUtc = null;
            IsActive = false;
            return;
         }

         TimeSpan left = pending.DueUtc - _time.GetUtcNow();
         Remaining = left > TimeSpan.Zero ? left : TimeSpan.Zero;
         Text = _describe(pending.IsBlocked);

         bool isNewCopy = _shownDueUtc != pending.DueUtc;
         _shownDueUtc = pending.DueUtc;
         IsActive = true;
         _startTimer();

         if (isNewCopy)
         {
            CountdownStarted?.Invoke(this, EventArgs.Empty);
         }
      }

      private string _describe(bool isBlocked)
      {
         if (isBlocked)
         {
            return Strings.Msg_ClipboardClearBlocked;
         }

         // Only a host that can scrub the system's clipboard history may promise it.
         string key = AppServices.Capabilities.SupportsClipboardHistoryScrub
            ? nameof(Strings.Msg_ClipboardClears)
            : nameof(Strings.Msg_ClipboardClearsMobile);
         return Strings.Format(key, (int)Math.Ceiling(Remaining.TotalSeconds));
      }

      private void _startTimer()
      {
         if (_timer is not null || AppServices.Timers is not { } timers)
         {
            return;
         }

         _timer = timers.Create();
         _timer.Interval = _refreshInterval;
         _timer.Tick += _timer_Tick;
         _timer.Start();
      }

      private void _stopTimer()
      {
         if (_timer is null)
         {
            return;
         }

         _timer.Tick -= _timer_Tick;
         _timer.StopTimer();
         _timer.Dispose();
         _timer = null;
      }

      private void _clipboard_PendingClearChanged(object? sender, EventArgs e) => _refresh();

      private void _timer_Tick(object? sender, EventArgs e) => _refresh();
   }
}
