using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The app's clipboard (<see cref="ClipboardService"/>): a copy with a delay waits
   /// for its clear until the clipboard no longer holds it, whatever another program
   /// does with the clipboard meanwhile.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class ClipboardServiceTests
   {
      private static readonly TimeSpan _delay = TimeSpan.FromSeconds(30);

      private readonly FakeClipboardPlatform _platform = new();
      private readonly ManualTimeProvider _time = new();
      private readonly RecordingLog _log = new();
      private ClipboardService _clipboard = null!;
      private int _changes;

      [TestInitialize]
      public void Initialize()
      {
         AppServices.Reset();
         AppServices.Log = _log;
         _clipboard = new ClipboardService(_platform, _time);
         _clipboard.PendingClearChanged += (_, _) => _changes++;
      }

      [TestCleanup]
      public void Cleanup() => AppServices.Reset();

      [TestMethod]
      /*
       * A copy with a delay stays until it is due, then goes, and nothing is tried
       * after that. The host registers no UI timers here: the clear cannot depend on
       * them. The state changes twice, for the copy and for its end.
      */
      public void Case01_Copy_IsClearedWhenDue()
      {
         _ = AppServices.Timers.Should().BeNull();

         _clipboard.SetText("secret", _delay);

         _ = _platform.Content.Should().Be("secret");
         _ = _platform.LastClearAfter.Should().Be(_delay);
         _ = _clipboard.PendingClear.Should().Be(new PendingClipboardClear(_time.GetUtcNow() + _delay, IsBlocked: false));
         _ = _changes.Should().Be(1);

         _time.Advance(_delay - TimeSpan.FromMilliseconds(1));
         _ = _platform.Content.Should().Be("secret", "it is not due yet");

         _time.Advance(TimeSpan.FromMilliseconds(1));
         _ = _platform.Content.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();
         _ = _changes.Should().Be(2);

         _time.Advance(TimeSpan.FromHours(1));
         _ = _platform.ClearCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * A copy without a delay replaces an earlier one, which has nothing left to
       * clear: the new text stays.
      */
      public void Case02_CopyWithoutDelay_EndsAnEarlierCountdown()
      {
         _clipboard.SetText("secret", _delay);

         _clipboard.SetText("plain");

         _ = _platform.LastClearAfter.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();
         _ = _changes.Should().Be(2);

         _time.Advance(TimeSpan.FromHours(1));
         _ = _platform.Content.Should().Be("plain");
         _ = _platform.ClearCount.Should().Be(0);
      }

      [TestMethod]
      [DataRow("another secret")]
      [DataRow("secret")]
      /*
       * A new copy has its own countdown, even with the same text: the earlier one no
       * longer clears anything.
      */
      public void Case03_NewCopy_RestartsTheCountdown(string next)
      {
         _clipboard.SetText("secret", _delay);
         _time.Advance(TimeSpan.FromSeconds(20));

         _clipboard.SetText(next, _delay);
         _time.Advance(TimeSpan.FromSeconds(20));

         _ = _platform.Content.Should().Be(next, "the first countdown ended with its copy");
         _ = _platform.ClearCount.Should().Be(0);

         _time.Advance(TimeSpan.FromSeconds(10));
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * Another program holds the clipboard when the clear is due: the copy goes on
       * waiting, marked as blocked, and the clear is tried again after 5, 10, 20 and
       * 40 seconds, then every minute, until it works. The whole wait is one change of
       * state and one warning, which does not quote the text.
      */
      public void Case04_RefusedClear_IsTriedAgainUntilItWorks()
      {
         DateTimeOffset due = _time.GetUtcNow() + _delay;
         _clipboard.SetText("secret", _delay);
         _platform.IsHeld = true;

         _time.Advance(_delay);

         int tries = 1;
         _ = _platform.ClearCount.Should().Be(tries);
         _ = _clipboard.PendingClear.Should().Be(new PendingClipboardClear(due, IsBlocked: true));
         _ = _changes.Should().Be(2);

         foreach (int seconds in new[] { 5, 10, 20, 40, 60, 60 })
         {
            _time.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(1));
            _ = _platform.ClearCount.Should().Be(tries, "the next try waits {0} s", seconds);

            _time.Advance(TimeSpan.FromMilliseconds(1));
            tries++;
            _ = _platform.ClearCount.Should().Be(tries, "{0} s went by", seconds);
         }

         _ = _changes.Should().Be(2, "it is still the same copy, still blocked");
         _ = _log.Messages.Should().ContainSingle()
            .Which.Should().StartWith("WARN Clipboard").And.NotContain("secret");

         _platform.IsHeld = false;
         _time.Advance(TimeSpan.FromMinutes(1));

         _ = _platform.Content.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();
         _ = _changes.Should().Be(3);

         _time.Advance(TimeSpan.FromHours(1));
         _ = _platform.ClearCount.Should().Be(tries + 1);
      }

      [TestMethod]
      /*
       * What someone else copied meanwhile is left alone. The app's copy is gone all
       * the same, so its countdown ends.
      */
      public void Case05_ReplacedContent_IsLeftAlone()
      {
         _clipboard.SetText("secret", _delay);
         _platform.Content = "someone else's";

         _time.Advance(_delay);

         _ = _platform.Content.Should().Be("someone else's");
         _ = _clipboard.PendingClear.Should().BeNull();
         _ = _changes.Should().Be(2);
         _ = _log.Messages.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * "Clear now", the end of a session and the exit do not wait for the countdown.
       * When no copy waits for a clear, the clipboard is not touched.
      */
      public void Case06_ClearNow_ClearsAtOnce()
      {
         _clipboard.ClearIfStillOwned();
         _clipboard.SetText("plain");
         _clipboard.ClearIfStillOwned();

         _ = _platform.ClearCount.Should().Be(0);
         _ = _platform.Content.Should().Be("plain");

         _clipboard.SetText("secret", _delay);
         _clipboard.ClearIfStillOwned();

         _ = _platform.Content.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();

         _time.Advance(TimeSpan.FromHours(1));
         _ = _platform.ClearCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * The exit asks several times in a row, and each refused try can freeze the UI:
       * a request within a second of a refusal does nothing. The refusal is about that
       * copy only: a newer one is cleared at once.
      */
      public void Case07_ClearsInARow_CostOneTry()
      {
         _clipboard.SetText("secret", _delay);
         _platform.IsHeld = true;

         _clipboard.ClearIfStillOwned();
         _clipboard.ClearIfStillOwned();
         _time.Advance(TimeSpan.FromMilliseconds(999));
         _clipboard.ClearIfStillOwned();

         _ = _platform.ClearCount.Should().Be(1);
         _ = _clipboard.PendingClear!.IsBlocked.Should().BeTrue();

         _time.Advance(TimeSpan.FromMilliseconds(1));
         _clipboard.ClearIfStillOwned();
         _ = _platform.ClearCount.Should().Be(2);

         _platform.IsHeld = false;
         _clipboard.SetText("another secret", _delay);
         _clipboard.ClearIfStillOwned();
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * A copy the system refuses leaves the clipboard as it was: the earlier copy
       * keeps its countdown, and nobody is told about a new secret.
      */
      public void Case08_CopyNotWritten_ChangesNothing()
      {
         _clipboard.SetText("secret", _delay);
         PendingClipboardClear? pending = _clipboard.PendingClear;
         int copied = 0;
         _clipboard.SecretCopied += (_, _) => copied++;
         _platform.IsHeld = true;

         _clipboard.SetText("another secret", TimeSpan.FromMinutes(5));

         _ = copied.Should().Be(0);
         _ = _clipboard.PendingClear.Should().BeSameAs(pending);
         _ = _changes.Should().Be(1);

         _platform.IsHeld = false;
         _time.Advance(_delay);
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * Listeners learn about a secret once its clear is armed: one that fails cannot
       * leave the copy without it. A copy without a delay is no secret.
      */
      public void Case09_SecretCopied_IsRaisedOnceTheClearIsArmed()
      {
         List<string> copied = [];
         _clipboard.SecretCopied += (_, e) =>
         {
            copied.Add(e.Text);
            throw new InvalidOperationException(_clipboard.PendingClear is null ? "not armed" : "listener");
         };

         _clipboard.SetText("plain");
         Action copy = () => _clipboard.SetText("secret", _delay);

         _ = copy.Should().Throw<InvalidOperationException>().WithMessage("listener");
         _ = copied.Should().Equal("secret");

         _time.Advance(_delay);
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * A due clear waits for its turn on a busy UI thread. A copy made meanwhile has
       * its own countdown, even with the same text: the queued clear leaves it alone.
      */
      public void Case10_QueuedClearOfAnOlderCopy_IsIgnored()
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         _clipboard.SetText("secret", _delay);
         _time.Advance(_delay);
         _ = _platform.ClearCount.Should().Be(0, "the UI thread is busy");

         _clipboard.SetText("secret", _delay);
         ui.RunPending();

         _ = _platform.ClearCount.Should().Be(0);
         _ = _platform.Content.Should().Be("secret");

         _time.Advance(_delay);
         ui.RunPending();
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * The app exits while a due clear still waits for the UI thread, which may never
       * run it: the exit clears the copy itself.
      */
      public void Case11_ExitWhileADueClearIsQueued_StillClears()
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         _clipboard.SetText("secret", _delay);
         _time.Advance(_delay);

         _clipboard.ClearIfStillOwned();

         _ = _platform.Content.Should().BeNull();

         ui.RunPending();
         _ = _platform.ClearCount.Should().Be(1, "the queued clear has nothing left to do");
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The platform can let other work in while it clears. A copy made then keeps its
       * own countdown, whether the clear of the earlier one works or is refused.
      */
      public void Case12_CopyMadeDuringAClear_KeepsItsCountdown(bool isRefused)
      {
         _clipboard.SetText("secret", _delay);
         _platform.Clearing = () =>
         {
            _platform.Clearing = null;
            _clipboard.SetText("another secret", _delay);
            _platform.IsHeld = isRefused;
         };

         _time.Advance(_delay);

         _ = _platform.Content.Should().Be("another secret");
         _ = _clipboard.PendingClear.Should().Be(new PendingClipboardClear(_time.GetUtcNow() + _delay, IsBlocked: false));

         _platform.IsHeld = false;
         _time.Advance(_delay);
         _ = _platform.Content.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();
      }

      [TestMethod]
      /*
       * A platform that fails instead of refusing does not lose the clear: the failure
       * is reported, then counts as a refusal. The copy is marked as blocked, asking
       * again at once does not fail again, and the next try is armed.
      */
      public void Case13_PlatformFails_CountsAsARefusal()
      {
         _clipboard.SetText("secret", _delay);
         _platform.Clearing = static () => throw new InvalidOperationException("platform");

         Action clear = _clipboard.ClearIfStillOwned;

         _ = clear.Should().Throw<InvalidOperationException>().WithMessage("platform");
         _ = _clipboard.PendingClear!.IsBlocked.Should().BeTrue();
         _ = clear.Should().NotThrow();
         _ = _platform.ClearCount.Should().Be(1);

         _platform.Clearing = null;
         _time.Advance(TimeSpan.FromSeconds(5));
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * The history scrub is the platform's: it receives each text once, in a set
       * looked up for every entry of the history.
      */
      public async Task Case14_HistoryScrub_ForwardsTheTexts()
      {
         HashSet<string> texts = ["third"];

         _ = (await _clipboard.RemoveAllOccurrenceAsync(["first", "second", "first"])).Should().Be(2);
         _ = (await _clipboard.RemoveAllOccurrenceAsync(texts)).Should().Be(1);

         _ = _platform.HistoryScrubs.Should().HaveCount(2);
         _ = _platform.HistoryScrubs[0].Should().BeEquivalentTo("first", "second");
         _ = _platform.HistoryScrubs[1].Should().BeSameAs(texts);
      }

      [TestMethod]
      /*
       * An empty text is not copied and replaces nothing. A delay of zero or less never
       * clears the copy; one in whole seconds, as the vault's settings give it, does.
      */
      public void Case15_EmptyTextOrNoDelay_ArmsNothing()
      {
         _clipboard.SetText("plain");
         _clipboard.SetText(string.Empty, _delay);
         _clipboard.SetText(null!, 30);
         _ = _platform.Content.Should().Be("plain");

         _clipboard.SetText("kept", 0);
         _clipboard.SetText("kept", -1);
         _clipboard.SetText("kept", TimeSpan.Zero);
         _ = _platform.LastClearAfter.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();
         _ = _changes.Should().Be(0);

         _clipboard.SetText("secret", 30);
         _ = _platform.LastClearAfter.Should().Be(TimeSpan.FromSeconds(30));
         _ = _clipboard.PendingClear.Should().NotBeNull();
      }

      [TestMethod]
      public void Case16_MissingParts_AreRefused()
      {
         Action withoutPlatform = static () => _ = new ClipboardService(null!);
         Action withoutTexts = () => _ = _clipboard.RemoveAllOccurrenceAsync(null!);

         _ = withoutPlatform.Should().Throw<ArgumentNullException>();
         _ = withoutTexts.Should().Throw<ArgumentNullException>();
      }

      [TestMethod]
      /*
       * Another thread asks for a clear just as the UI thread makes it: once its turn
       * comes, nothing is left to clear.
      */
      public void Case17_ClearAskedFromTwoThreads_RunsOnce()
      {
         _clipboard.SetText("secret", _delay);
         AppServices.Ui = new BusyUiDispatcher(_clipboard.ClearIfStillOwned);

         _clipboard.ClearIfStillOwned();

         _ = _platform.ClearCount.Should().Be(1);
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      [DataRow(2, 1)]
      [DataRow(0, 0)]
      /*
       * The waits between two tries grow up to a minute. "Clear now" tries at once, or
       * not when it was clicked while a try that was refused froze the UI. Either way it
       * starts the waits over: the next try comes after 5 seconds, not after a minute.
      */
      public void Case18_ClearNow_StartsTheWaitsOver(int secondsAfterARefusal, int triesAtOnce)
      {
         _clipboard.SetText("secret", _delay);
         _platform.IsHeld = true;
         _time.Advance(_delay + TimeSpan.FromSeconds(5 + 10 + 20 + 40));
         int tries = 5;
         _ = _platform.ClearCount.Should().Be(tries);

         _time.Advance(TimeSpan.FromSeconds(secondsAfterARefusal));
         _clipboard.ClearIfStillOwned();
         tries += triesAtOnce;
         _ = _platform.ClearCount.Should().Be(tries);

         _time.Advance(TimeSpan.FromSeconds(5));
         _ = _platform.ClearCount.Should().Be(tries + 1);

         _time.Advance(TimeSpan.FromSeconds(10));
         _ = _platform.ClearCount.Should().Be(tries + 2);

         _platform.IsHeld = false;
         _time.Advance(TimeSpan.FromSeconds(20));
         _ = _platform.Content.Should().BeNull();
         _ = _platform.ClearCount.Should().Be(tries + 3);
      }

      [TestMethod]
      /*
       * A refused try can last, with the UI frozen. The wait before the next one starts
       * when it ends: counted from its start, it would be over by then, and the tries
       * would follow each other.
      */
      public void Case19_LongRefusedTry_TheNextOneStillWaits()
      {
         _clipboard.SetText("secret", _delay);
         _platform.IsHeld = true;
         _platform.Clearing = () =>
         {
            _platform.Clearing = null;
            _time.Advance(TimeSpan.FromSeconds(30));
         };

         _clipboard.ClearIfStillOwned();
         _ = _platform.ClearCount.Should().Be(1, "nothing else is tried meanwhile");

         _time.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromMilliseconds(1));
         _ = _platform.ClearCount.Should().Be(1);

         _time.Advance(TimeSpan.FromMilliseconds(1));
         _ = _platform.ClearCount.Should().Be(2);
      }

      [TestMethod]
      /*
       * Nothing tries again once the app is gone: the last try does not wait for a
       * second after a refusal, as the other requests do. When no copy waits for a
       * clear, the clipboard is not touched.
      */
      public void Case20_ClearBeforeExit_TriesRightAfterARefusal()
      {
         _clipboard.SetText("plain");
         _clipboard.ClearBeforeExit();
         _ = _platform.ClearCount.Should().Be(0);
         _ = _platform.Content.Should().Be("plain");

         _clipboard.SetText("secret", _delay);
         _platform.IsHeld = true;
         _clipboard.ClearIfStillOwned();
         _platform.IsHeld = false;
         _clipboard.ClearIfStillOwned();
         _ = _platform.Content.Should().Be("secret", "it was refused just before");

         _clipboard.ClearBeforeExit();

         _ = _platform.ClearCount.Should().Be(2);
         _ = _platform.Content.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();
      }

      [TestMethod]
      /*
       * A copy that must be known to be written, such as a cut, says so, with or without
       * a delay. A refused one, or an empty text, leaves the clipboard as it was.
      */
      public void Case21_TrySetText_TellsWhetherTheTextWasWritten()
      {
         _ = _clipboard.TrySetText("kept", 0).Should().BeTrue();
         _ = _platform.Content.Should().Be("kept");
         _ = _clipboard.PendingClear.Should().BeNull();

         _ = _clipboard.TrySetText("secret", 30).Should().BeTrue();
         _ = _platform.Content.Should().Be("secret");
         _ = _platform.LastClearAfter.Should().Be(TimeSpan.FromSeconds(30));
         _ = _clipboard.PendingClear.Should().NotBeNull();

         _ = _clipboard.TrySetText(string.Empty, 30).Should().BeFalse();
         _platform.IsHeld = true;
         _ = _clipboard.TrySetText("another secret", 30).Should().BeFalse();
         _ = _platform.Content.Should().Be("secret");
      }

      [TestMethod]
      /*
       * The timer stops while the device sleeps. The copy goes as soon as the app is back,
       * and nothing is tried after that.
      */
      public void Case22_ClearIfDue_AfterASleep_ClearsAtOnce()
      {
         _clipboard.SetText("secret", _delay);
         _time.ShiftClock(_delay);

         _clipboard.ClearIfDue();

         _ = _platform.Content.Should().BeNull();
         _ = _clipboard.PendingClear.Should().BeNull();
         _clipboard.ClearIfDue();
         _time.Advance(TimeSpan.FromHours(1));
         _ = _platform.ClearCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * A copy that is not due keeps its delay, and one without a delay is left alone.
      */
      public void Case23_ClearIfDue_BeforeTheTime_DoesNothing()
      {
         _clipboard.SetText("plain");
         _clipboard.ClearIfDue();

         _clipboard.SetText("secret", _delay);
         _time.Advance(_delay - TimeSpan.FromMilliseconds(1));
         _clipboard.ClearIfDue();
         _ = _platform.ClearCount.Should().Be(0);

         _time.Advance(TimeSpan.FromMilliseconds(1));
         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * The clock was set back since the copy, and the timer has not fired yet: the steady
       * clock tells that the copy is due.
      */
      public void Case24_ClearIfDue_AfterTheClockWasSetBack_StillClears()
      {
         _clipboard.SetText("secret", _delay);
         _time.ShiftClock(TimeSpan.FromHours(-1));
         _time.AdvanceWithoutTimers(_delay);

         _clipboard.ClearIfDue();

         _ = _platform.Content.Should().BeNull();
      }

      [TestMethod]
      /*
       * A hidden app may be refused the clipboard. Back on screen, it tries at once, even
       * right after a refusal.
      */
      public void Case25_ClearIfDue_AfterARefusal_TriesAtOnce()
      {
         _clipboard.SetText("secret", _delay);
         _platform.IsHeld = true;
         _time.Advance(_delay);
         _ = _clipboard.PendingClear!.IsBlocked.Should().BeTrue();
         _platform.IsHeld = false;

         _clipboard.ClearIfDue();

         _ = _platform.ClearCount.Should().Be(2);
         _ = _platform.Content.Should().BeNull();
      }

      /// <summary>A UI thread that finishes <paramref name="before"/> ahead of each call.</summary>
      private sealed class BusyUiDispatcher(Action before) : IUiDispatcher
      {
         private bool _onUiThread;

         public void Post(Action action) => Send(action);

         public void Send(Action action)
         {
            _onUiThread = true;
            before();
            action();
            _onUiThread = false;
         }

         public T Send<T>(Func<T> func) => throw new NotSupportedException();

         public bool CheckAccess() => _onUiThread;
      }
   }
}
