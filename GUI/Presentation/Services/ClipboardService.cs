using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// The app's clipboard, on top of the host's <see cref="IClipboardPlatform"/>.
   /// A copy with a delay waits for its clear (<see cref="PendingClear"/>) until the
   /// clipboard no longer holds it: when the platform refuses the clear, it is tried
   /// again after 5, 10, 20 and 40 seconds, then every minute. The wait grows because
   /// a refused try can freeze the UI (about a second on Windows).
   /// <para>
   /// The state changes on the UI thread only, so no lock is held while the platform
   /// or a listener runs. The clear does not go through <see cref="AppServices.Timers"/>:
   /// a host that registers none would silently keep every copy.
   /// </para>
   /// </summary>
   internal sealed class ClipboardService(IClipboardPlatform platform, TimeProvider? time = null) : IClipboardService
   {
      private static readonly TimeSpan _firstRetryDelay = TimeSpan.FromSeconds(5);
      private static readonly TimeSpan _longestRetryDelay = TimeSpan.FromMinutes(1);
      private static readonly TimeSpan _restAfterRefusal = TimeSpan.FromSeconds(1);

      private readonly IClipboardPlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));
      private readonly TimeProvider _time = time ?? TimeProvider.System;

      private volatile PendingClipboardClear? _pending;

      // The copy waiting for its clear, as the platform names it.
      private object? _copy;
      private ITimer? _timer;

      // Numbers the timers: a clear queued by an earlier one, or a try during which
      // another copy or try came in, no longer decides anything.
      private int _arming;
      private TimeSpan _retryDelay;
      private long? _refusedAt;

      public event EventHandler<ClipboardSecretCopiedEventArgs>? SecretCopied;

      public event EventHandler? PendingClearChanged;

      public PendingClipboardClear? PendingClear => _pending;

      public void SetText(string text, TimeSpan? autoClearAfter = null)
      {
         if (!string.IsNullOrEmpty(text))
         {
            UiThread.Send(() => _write(text, autoClearAfter > TimeSpan.Zero ? autoClearAfter : null));
         }
      }

      public void SetText(string text, int autoClearAfter)
         => SetText(text, autoClearAfter > 0 ? TimeSpan.FromSeconds(autoClearAfter) : null);

      public Task<int> RemoveAllOccurrenceAsync(IEnumerable<string> removeList, CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(removeList);

         return _platform.RemoveFromHistoryAsync(
            removeList as IReadOnlySet<string> ?? removeList.ToHashSet(),
            cancellationToken);
      }

      public void ClearIfStillOwned()
      {
         // Nothing to clear: no need to wait for the UI thread.
         if (_pending is not null)
         {
            UiThread.Send(_clearNow);
         }
      }

      private void _write(string text, TimeSpan? clearAfter)
      {
         // Not written: the clipboard keeps what it held, and an earlier copy its clear.
         if (_platform.Write(text, clearAfter) is not { } copy)
         {
            return;
         }

         PendingClipboardClear? before = _pending;
         _forget();

         if (clearAfter is { } delay)
         {
            _copy = copy;
            _retryDelay = _firstRetryDelay;
            _pending = new PendingClipboardClear(_time.GetUtcNow() + delay, IsBlocked: false);
            _ = _arm(delay);

            // Once the clear is armed: a listener that fails cannot leave a copy without it.
            SecretCopied?.Invoke(this, new ClipboardSecretCopiedEventArgs(text));
         }

         _raiseIfChanged(before);
      }

      private void _clearNow()
      {
         // An exit asks several times in a row: one refusal is enough.
         if (_refusedAt is not { } refusedAt || _time.GetElapsedTime(refusedAt) >= _restAfterRefusal)
         {
            _tryClear();
         }
      }

      private void _clearWhenDue(int arming)
      {
         if (arming == _arming)
         {
            _tryClear();
         }
      }

      private void _tryClear()
      {
         if (_copy is not { } copy)
         {
            return;
         }

         // The next try is armed first: whatever happens in this one, the clear stays pending.
         int arming = _arm(_retryDelay);
         TimeSpan longer = _retryDelay + _retryDelay;
         _retryDelay = longer < _longestRetryDelay ? longer : _longestRetryDelay;

         bool isGone = _platform.TryClear(copy);

         // The platform can let other work in while it runs: a newer copy, or another
         // try, then stands.
         if (arming == _arming)
         {
            _settle(isGone);
         }
      }

      private void _settle(bool isGone)
      {
         PendingClipboardClear? before = _pending;

         if (isGone)
         {
            _forget();
         }
         else
         {
            _refusedAt = _time.GetTimestamp();

            if (before is { IsBlocked: false })
            {
               AppServices.Log.Warn("Clipboard: the system refused to clear a copy; trying again until it is gone.");
               _pending = before with { IsBlocked = true };
            }
         }

         _raiseIfChanged(before);
      }

      // The timer runs on a pool thread and never waits for the UI thread, which may
      // be closing.
      private int _arm(TimeSpan delay)
      {
         int arming = ++_arming;
         _timer?.Dispose();
         _timer = _time.CreateTimer(
            _ => UiThread.Post(() => _clearWhenDue(arming)),
            state: null,
            delay,
            Timeout.InfiniteTimeSpan);
         return arming;
      }

      private void _forget()
      {
         _arming++;
         _timer?.Dispose();
         _timer = null;
         _copy = null;
         _refusedAt = null;
         _pending = null;
      }

      private void _raiseIfChanged(PendingClipboardClear? before)
      {
         if (before != _pending)
         {
            PendingClearChanged?.Invoke(this, EventArgs.Empty);
         }
      }
   }
}
