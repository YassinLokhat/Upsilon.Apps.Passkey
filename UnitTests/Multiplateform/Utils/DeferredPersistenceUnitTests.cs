using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Utils
{
   [TestClass]
   public sealed class DeferredPersistenceUnitTests
   {
      // Only reached by a test that fails: long enough for a loaded machine.
      private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);

      [TestMethod]
      /*
       * Multiple Schedule calls coalesce into a single persist when Flush runs.
      */
      public void Case01_ScheduleCoalescesIntoSingleFlush()
      {
         int persistCount = 0;
         using DeferredPersistence deferred = new(() => persistCount++);

         deferred.Schedule();
         deferred.Schedule();
         deferred.Schedule();
         deferred.Flush();

         _ = persistCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * Flush is a no-op when nothing is dirty.
      */
      public void Case02_FlushWhenCleanDoesNotPersist()
      {
         int persistCount = 0;
         using DeferredPersistence deferred = new(() => persistCount++);

         deferred.Flush();

         _ = persistCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * Cancel drops pending work so a later Flush does not write.
      */
      public void Case03_CancelDropsPendingWork()
      {
         int persistCount = 0;
         using DeferredPersistence deferred = new(() => persistCount++);

         deferred.Schedule();
         deferred.Cancel();
         deferred.Flush();

         _ = persistCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * Dispose drops dirty work without calling persist (callers must Flush first).
      */
      public void Case04_DisposeDropsDirtyWithoutPersisting()
      {
         int persistCount = 0;
         using DeferredPersistence deferred = new(() => persistCount++);

         deferred.Schedule();
         deferred.Dispose();
         deferred.Flush();

         _ = persistCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * Schedule after Dispose throws ObjectDisposedException.
      */
      public void Case05_ScheduleAfterDisposeThrows()
      {
         DeferredPersistence deferred = new(() => { });
         deferred.Dispose();

         Action schedule = () => deferred.Schedule();
         schedule.Should().Throw<ObjectDisposedException>();
      }

      [TestMethod]
      /*
       * When an explicit Flush fails, dirty is re-armed so a later Flush retries.
      */
      public void Case06_FailedFlushRearmsDirtyForLaterRetry()
      {
         int persistCount = 0;
         bool failOnce = true;
         using DeferredPersistence deferred = new(() =>
         {
            persistCount++;
            if (failOnce)
            {
               failOnce = false;
               throw new InvalidOperationException("simulated disk failure");
            }
         });

         deferred.Schedule();

         Action firstFlush = () => deferred.Flush();
         firstFlush.Should().Throw<InvalidOperationException>();
         _ = persistCount.Should().Be(1);

         deferred.Flush();
         _ = persistCount.Should().Be(2);
      }

      [TestMethod]
      /*
       * A later Schedule after a successful Flush arms a new persist.
      */
      public void Case07_ScheduleAfterFlushPersistsAgain()
      {
         int persistCount = 0;
         using DeferredPersistence deferred = new(() => persistCount++);

         deferred.Schedule();
         deferred.Flush();
         deferred.Schedule();
         deferred.Flush();

         _ = persistCount.Should().Be(2);
      }

      [TestMethod]
      [DataRow(typeof(IOException))]
      [DataRow(typeof(UnauthorizedAccessException))]
      [DataRow(typeof(ObjectDisposedException))]
      [DataRow(typeof(InvalidOperationException))]
      [DataRow(typeof(CorruptedSourceException))]
      [DataRow(typeof(InvalidDataException))]
      /*
       * A failure on the debounce timer (ThreadPool) must not escape and kill
       * the process: a disk that refuses the write, a vault deleted meanwhile,
       * an archive damaged or too large. Dirty is re-armed so the next explicit
       * Flush retries.
      */
      public void Case08_TimerFailureIsSwallowedAndRetriedOnFlush(Type failure)
      {
         int persistCount = 0;
         using ManualResetEventSlim timerAttempted = new(false);
         using DeferredPersistence deferred = new(() =>
         {
            if (Interlocked.Increment(ref persistCount) == 1)
            {
               timerAttempted.Set();
               throw (Exception)Activator.CreateInstance(failure, "simulated failure")!;
            }
         }, TimeSpan.FromMilliseconds(20));

         deferred.Schedule();

         _ = timerAttempted.Wait(_timeout).Should().BeTrue();

         // Waits for the timer's failed write, which re-arms dirty.
         deferred.Flush();

         _ = Volatile.Read(ref persistCount).Should().Be(2);
      }

      [TestMethod]
      /*
       * A Flush that comes while the timer is writing returns once that write
       * has ended, and does not write a second time.
      */
      public void Case09_FlushWaitsForTheTimersWrite()
      {
         int persistCount = 0;
         using ManualResetEventSlim writing = new(false);
         using ManualResetEventSlim release = new(false);
         using DeferredPersistence deferred = new(() =>
         {
            writing.Set();
            _ = release.Wait(_timeout);
            _ = Interlocked.Increment(ref persistCount);
         }, TimeSpan.FromMilliseconds(20));

         deferred.Schedule();
         _ = writing.Wait(_timeout).Should().BeTrue();

         Task flush = _start(deferred.Flush);
         bool returnedDuringTheWrite = flush.Wait(TimeSpan.FromMilliseconds(200));

         release.Set();
         _ = returnedDuringTheWrite.Should().BeFalse();
         _ = flush.Wait(_timeout).Should().BeTrue();
         _ = Volatile.Read(ref persistCount).Should().Be(1);
      }

      [TestMethod]
      /*
       * Dispose returns once the timer's write has ended: the vault is torn
       * down right after it, and nothing may still be writing to it.
      */
      public void Case10_DisposeWaitsForTheTimersWrite()
      {
         int persistCount = 0;
         using ManualResetEventSlim writing = new(false);
         using ManualResetEventSlim release = new(false);
         using DeferredPersistence deferred = new(() =>
         {
            writing.Set();
            _ = release.Wait(_timeout);
            _ = Interlocked.Increment(ref persistCount);
         }, TimeSpan.FromMilliseconds(20));

         deferred.Schedule();
         _ = writing.Wait(_timeout).Should().BeTrue();

         Task dispose = _start(deferred.Dispose);
         bool returnedDuringTheWrite = dispose.Wait(TimeSpan.FromMilliseconds(200));

         release.Set();
         _ = returnedDuringTheWrite.Should().BeFalse();
         _ = dispose.Wait(_timeout).Should().BeTrue();
         _ = Volatile.Read(ref persistCount).Should().Be(1);
      }

      /// <summary>
      /// Runs <paramref name="action"/> on another thread and returns once it has
      /// begun, so that a check that it is still waiting means something.
      /// </summary>
      private static Task _start(Action action)
      {
         TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
         Task running = Task.Run(() =>
         {
            started.SetResult();
            action();
         });
         _ = started.Task.Wait(_timeout).Should().BeTrue();

         return running;
      }
   }
}
