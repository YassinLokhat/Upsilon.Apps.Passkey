using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Controls;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The "Copied. Clears in N s…" strip (<see cref="ClipboardStatusViewModel"/>), over
   /// the app's clipboard and a clock moved by hand.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class ClipboardStatusViewModelTests
   {
      private static readonly TimeSpan _delay = TimeSpan.FromSeconds(30);

      private readonly FakeClipboardPlatform _platform = new();
      private readonly ManualTimeProvider _time = new();
      private readonly FakeTimerFactory _timers = new();
      private ClipboardService _clipboard = null!;
      private ClipboardStatusViewModel _strip = null!;
      private int _countdowns;

      [TestInitialize]
      public void Initialize()
      {
         AppServices.Reset();
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         _clipboard = new ClipboardService(_platform, _time);
         AppServices.Clipboard = _clipboard;
         AppServices.Timers = _timers;
         _strip = new ClipboardStatusViewModel(_time);
         _strip.CountdownStarted += (_, _) => _countdowns++;
      }

      [TestCleanup]
      public void Cleanup()
      {
         _strip.Stop();
         AppServices.Reset();
      }

      [TestMethod]
      /*
       * The strip shows with a copy that will be cleared, counts the seconds left,
       * rounded up, and hides with it.
      */
      public void Case01_CountsDownThenHides()
      {
         _strip.Start();
         _ = _strip.IsActive.Should().BeFalse();
         _ = _timers.Created.Should().BeEmpty("nothing counts down");

         _clipboard.SetText("secret", TimeSpan.FromSeconds(8.5));

         _ = _strip.IsActive.Should().BeTrue();
         _ = _strip.Remaining.Should().Be(TimeSpan.FromSeconds(8.5));
         _ = _strip.Text.Should().Be(Strings.Format(nameof(Strings.Msg_ClipboardClears), 9));
         FakeTimer timer = _timers.Last!;
         _ = timer.Interval.Should().Be(TimeSpan.FromMilliseconds(250));
         _ = timer.IsRunning.Should().BeTrue();

         _time.Advance(TimeSpan.FromSeconds(3));
         timer.Fire();
         _ = _strip.Text.Should().Be(Strings.Format(nameof(Strings.Msg_ClipboardClears), 6));

         _time.Advance(TimeSpan.FromSeconds(5.5));
         _ = _platform.Content.Should().BeNull();
         _ = _strip.IsActive.Should().BeFalse();
         _ = timer.IsRunning.Should().BeFalse();
         _ = timer.IsDisposed.Should().BeTrue();
      }

      [TestMethod]
      /*
       * The view restarts its motion once per copy, not on each tick, and a strip
       * started twice (WPF can load a view twice in a row) follows the clipboard once.
      */
      public void Case02_CountdownStarted_OncePerCopy()
      {
         _strip.Start();
         _strip.Start();

         _clipboard.SetText("secret", _delay);
         _ = _countdowns.Should().Be(1);

         _time.Advance(TimeSpan.FromSeconds(1));
         _timers.Last!.Fire();
         _ = _countdowns.Should().Be(1, "the same copy keeps its countdown");

         _clipboard.SetText("secret", _delay);
         _ = _countdowns.Should().Be(2);
         _ = _strip.Remaining.Should().Be(_delay);
         _ = _timers.Created.Should().ContainSingle("the running timer is enough");
      }

      [TestMethod]
      /*
       * When the clipboard refuses the clear, the strip stays and says so, for as long
       * as the copy does. It is the same copy: the motion does not restart.
      */
      public void Case03_RefusedClear_KeepsTheStrip_WithItsOwnText()
      {
         _strip.Start();
         _clipboard.SetText("secret", _delay);
         _platform.IsHeld = true;

         _time.Advance(_delay);
         _timers.Last!.Fire();

         _ = _strip.IsActive.Should().BeTrue();
         _ = _strip.Remaining.Should().Be(TimeSpan.Zero);
         _ = _strip.Text.Should().Be(Strings.Msg_ClipboardClearBlocked);
         _ = _countdowns.Should().Be(1);

         _platform.IsHeld = false;
         _time.Advance(TimeSpan.FromSeconds(5));
         _ = _strip.IsActive.Should().BeFalse();
      }

      [TestMethod]
      /*
       * A host that cannot scrub the system's clipboard history does not promise it.
      */
      public void Case04_WithoutHistoryScrub_TheTextDoesNotPromiseIt()
      {
         AppServices.Capabilities = HostCapabilities.Mobile;
         _strip.Start();

         _clipboard.SetText("secret", _delay);

         _ = _strip.Text.Should().Be(Strings.Format(nameof(Strings.Msg_ClipboardClearsMobile), 30))
            .And.NotContain("Windows");
      }

      [TestMethod]
      /*
       * The view unloads and loads again while a copy waits: the strip goes on with the
       * time left. A copy cleared while it was away hides it.
      */
      public void Case05_StopThenStart_FollowsTheClipboardAgain()
      {
         _strip.Start();
         _clipboard.SetText("secret", _delay);

         _strip.Stop();
         _ = _timers.Last!.IsDisposed.Should().BeTrue();

         _time.Advance(TimeSpan.FromSeconds(10));
         _strip.Start();

         _ = _strip.Text.Should().Be(Strings.Format(nameof(Strings.Msg_ClipboardClears), 20));
         _ = _timers.Last!.IsRunning.Should().BeTrue();
         _ = _countdowns.Should().Be(1, "the same copy keeps its countdown");

         _strip.Stop();
         _clipboard.ClearIfStillOwned();
         _ = _strip.IsActive.Should().BeTrue("a stopped strip follows nothing");

         _strip.Start();
         _ = _strip.IsActive.Should().BeFalse();
      }

      [TestMethod]
      /*
       * Without UI timers, the strip shows and hides with the copy, its text left as it
       * is. Without a clipboard, it shows nothing and "Clear now" does nothing.
      */
      public void Case06_WithoutTimersOrClipboard_DoesNotFail()
      {
         AppServices.Timers = null;
         _strip.Start();
         _clipboard.SetText("secret", _delay);
         _ = _strip.IsActive.Should().BeTrue();

         _clipboard.ClearIfStillOwned();
         _ = _strip.IsActive.Should().BeFalse();

         AppServices.Clipboard = null;
         _strip.Start();
         _strip.ClearCommand.Execute(null);
         _ = _strip.IsActive.Should().BeFalse();
      }

      [TestMethod]
      public void Case07_ClearCommand_ClearsNow()
      {
         _strip.Start();
         _clipboard.SetText("secret", _delay);

         _strip.ClearCommand.Execute(null);

         _ = _platform.Content.Should().BeNull();
         _ = _strip.IsActive.Should().BeFalse();
      }
   }
}
