using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>A system clipboard, which another program can also write to or hold.</summary>
   internal sealed class FakeClipboardPlatform : IClipboardPlatform
   {
      /// <summary>What the clipboard holds, whoever wrote it.</summary>
      public string? Content { get; set; }

      /// <summary>Another program holds the clipboard: it can be neither written nor cleared.</summary>
      public bool IsHeld { get; set; }

      /// <summary>How often a clear was tried, refused or not.</summary>
      public int ClearCount { get; private set; }

      /// <summary>The delay passed with the last copy.</summary>
      public TimeSpan? LastClearAfter { get; private set; }

      /// <summary>The texts of each history scrub.</summary>
      public List<IReadOnlySet<string>> HistoryScrubs { get; } = [];

      /// <summary>Runs inside each clear, once counted, before its result.</summary>
      public Action? Clearing { get; set; }

      public object? Write(string text, TimeSpan? clearAfter)
      {
         if (IsHeld)
         {
            return null;
         }

         Content = text;
         LastClearAfter = clearAfter;
         return new Copy(text);
      }

      public bool TryClear(object copy)
      {
         ClearCount++;
         Clearing?.Invoke();
         if (IsHeld)
         {
            return false;
         }

         if (Content == ((Copy)copy).Text)
         {
            Content = null;
         }

         return true;
      }

      public Task<int> RemoveFromHistoryAsync(IReadOnlySet<string> texts, CancellationToken cancellationToken)
      {
         HistoryScrubs.Add(texts);
         return Task.FromResult(texts.Count);
      }

      private sealed record Copy(string Text);
   }

   /// <summary>
   /// A clock that moves only with <see cref="Advance"/>, which fires the timers due
   /// on the way, on the calling thread. One-shot timers only.
   /// </summary>
   internal sealed class ManualTimeProvider : TimeProvider
   {
      private static readonly DateTimeOffset _start = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

      private readonly List<ManualTimer> _timers = [];
      private TimeSpan _elapsed;

      public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

      public override long TimestampFrequency => TimeSpan.TicksPerSecond;

      public override long GetTimestamp() => _elapsed.Ticks;

      public override DateTimeOffset GetUtcNow() => _start + _elapsed;

      public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
      {
         if (period != Timeout.InfiniteTimeSpan)
         {
            throw new NotSupportedException("One-shot timers only.");
         }

         ManualTimer timer = new(this, callback, state);
         _ = timer.Change(dueTime, period);
         return timer;
      }

      public void Advance(TimeSpan by)
      {
         TimeSpan target = _elapsed + by;
         while (_timers.Where(t => t.Due <= target).MinBy(static t => t.Due) is { } next)
         {
            _elapsed = next.Due;
            _ = _timers.Remove(next);
            next.Fire();
         }

         _elapsed = target;
      }

      private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
      {
         public TimeSpan Due { get; private set; }

         public void Fire() => callback(state);

         public bool Change(TimeSpan dueTime, TimeSpan period)
         {
            Dispose();
            Due = owner._elapsed + dueTime;
            owner._timers.Add(this);
            return true;
         }

         public void Dispose() => _ = owner._timers.Remove(this);

         public ValueTask DisposeAsync()
         {
            Dispose();
            return ValueTask.CompletedTask;
         }
      }
   }
}
