using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Coalesces rapid dirty marks into a single disk write after a short delay.
   /// <see cref="Flush"/> forces an immediate write of any pending work; call it
   /// before Close/Dispose so nothing is left sitting in the timer.
   /// <see cref="Flush"/> and <see cref="Dispose"/> wait for a write the timer
   /// has already started: never call them under a lock that write takes.
   /// </summary>
   internal sealed class DeferredPersistence : IDisposable
   {
      // Long enough to absorb a burst of field edits / activity events into one
      // ZIP rewrite, short enough that a crash shortly after editing still leaves
      // an autosave/activity file on disk.
      private static readonly TimeSpan _defaultDelay = TimeSpan.FromMilliseconds(500);

      private readonly Lock _gate = new();

      // Held during a whole write, and by Dispose. The dirty mark is cleared
      // before the write starts: without this lock, a Close in between would
      // find nothing pending and tear the vault down under the running write.
      // Schedule and Cancel take _gate only: they never wait for a write. Lock
      // order: _persisting, then _gate or the locks _persist takes (AutoSave or
      // ActivityCenter, then FileLocker).
      private readonly Lock _persisting = new();

      private readonly Action _persist;
      private readonly TimeSpan _delay;
      private Timer? _timer;
      private bool _dirty;
      private bool _disposed;

      internal DeferredPersistence(Action persist, TimeSpan? delay = null)
      {
         ArgumentNullException.ThrowIfNull(persist);
         _persist = persist;
         _delay = delay ?? _defaultDelay;
      }

      /// <summary>
      /// Marks pending work and (re)arms the debounce timer. Repeated calls within
      /// the configured delay collapse into a single persistence pass.
      /// </summary>
      internal void Schedule()
      {
         lock (_gate)
         {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _dirty = true;
            _timer ??= new Timer(_onTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _ = _timer.Change(_delay, Timeout.InfiniteTimeSpan);
         }
      }

      /// <summary>
      /// Writes immediately if anything is pending, and cancels the debounce timer.
      /// Safe to call when nothing is dirty. When it returns, everything that was
      /// pending is written, by this call or by the timer. If <c>_persist</c>
      /// throws, dirty is re-armed so a later Flush (or timer) can retry.
      /// </summary>
      internal void Flush()
      {
         lock (_persisting)
         {
            lock (_gate)
            {
               if (_disposed)
               {
                  return;
               }

               _cancelTimer_NoLock();

               if (!_dirty)
               {
                  return;
               }

               _dirty = false;
            }

            try
            {
               _persist();
            }
            catch
            {
               lock (_gate)
               {
                  _dirty = true;
               }

               throw;
            }
         }
      }

      /// <summary>
      /// Drops any pending write without touching the disk. Used when the pending
      /// state is discarded (e.g. AutoSave cleared after a successful Save).
      /// </summary>
      internal void Cancel()
      {
         lock (_gate)
         {
            if (_disposed)
            {
               return;
            }

            _dirty = false;
            _cancelTimer_NoLock();
         }
      }

      /// <summary>
      /// Drops any pending write, once a write already running has ended:
      /// nothing is written after it returns.
      /// </summary>
      public void Dispose()
      {
         lock (_persisting)
         {
            lock (_gate)
            {
               if (_disposed)
               {
                  return;
               }

               _disposed = true;
               _dirty = false;
               _cancelTimer_NoLock();
            }
         }
      }

      /// <summary>
      /// The ways a write to the vault file can fail: on the disk, on a vault
      /// deleted meanwhile (<see cref="ObjectDisposedException"/>, an
      /// <see cref="InvalidOperationException"/>), or on an archive damaged or
      /// over its size limit.
      /// </summary>
      internal static bool IsWriteFailure(Exception ex)
         => ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or CorruptedSourceException
            or InvalidDataException;

      // Runs on a ThreadPool thread: an escaping exception would terminate the
      // process. Flush re-arms dirty on failure, so the next explicit Flush
      // (Save / Close) retries and surfaces the error to the host.
      private void _onTimer(object? state)
      {
         try
         {
            Flush();
         }
         catch (Exception ex) when (IsWriteFailure(ex))
         {
            System.Diagnostics.Trace.TraceWarning($"Deferred persistence failed: {ex.GetType().Name}");
         }
      }

      private void _cancelTimer_NoLock()
      {
         if (_timer is null)
         {
            return;
         }

         _ = _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
         _timer.Dispose();
         _timer = null;
      }
   }
}
