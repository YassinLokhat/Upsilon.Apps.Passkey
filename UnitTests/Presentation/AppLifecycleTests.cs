using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The screens that Android starts and stops (<see cref="AppLifecycle"/>), and what the app makes of
   /// them (<see cref="AppBackground"/>).
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class AppLifecycleTests
   {
      private static readonly TimeSpan _tooLong = TimeSpan.FromSeconds(AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);

      private readonly AppLifecycle _lifecycle = new();
      private readonly ManualTimeProvider _time = new();
      private readonly List<string> _events = [];

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Reset();
         _lifecycle.EnteredBackground += (_, _) => _events.Add("left");
         _lifecycle.Resumed += (_, _) => _events.Add("back");
         _lifecycle.FocusGained += (_, _) => _events.Add("focus");
         AppServices.Background = new AppBackground(_lifecycle, _time);
         AppServices.Background.ReturnedLate += (_, _) => _events.Add("too late");
      }

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      /*
       * One screen that stops, then starts again: one departure, one return. The first start of the
       * process is not a return.
       */
      public void Case01_StopThenStart_IsOneDepartureAndOneReturn()
      {
         _lifecycle.Start();
         _ = _events.Should().BeEmpty();

         _lifecycle.Stop(isReplaced: false);
         _ = _events.Should().Equal("left");
         _time.Advance(_tooLong);
         _lifecycle.Start();
         _ = _events.Should().Equal("left", "back", "too late");

         _lifecycle.Stop(isReplaced: false);
         _lifecycle.Start();
         _ = _events.Should().Equal("left", "back", "too late", "left", "back");
      }

      [TestMethod]
      /*
       * The size of the text changes on screen: Android replaces the screen, and the user has not
       * left. A departure from the new one counts.
       */
      public void Case02_ReplacedScreen_IsNoDeparture()
      {
         _lifecycle.Start();
         _lifecycle.Stop(isReplaced: true);
         _time.Advance(_tooLong);
         _lifecycle.Start();
         _ = _events.Should().BeEmpty();

         _lifecycle.Stop(isReplaced: false);
         _ = _events.Should().Equal("left");
      }

      [TestMethod]
      /*
       * With two screens, the user leaves with the last one, whichever starts or stops first.
       */
      public void Case03_TwoScreens_LeaveWithTheLastOne()
      {
         _lifecycle.Start();
         _lifecycle.Start();
         _lifecycle.Stop(isReplaced: false);
         _lifecycle.Start();
         _lifecycle.Stop(isReplaced: false);
         _ = _events.Should().BeEmpty();

         _lifecycle.Stop(isReplaced: false);
         _lifecycle.Start();
         _lifecycle.Start();
         _ = _events.Should().Equal("left", "back");
      }

      [TestMethod]
      /*
       * Each window that gets the focus tells it, on screen for long or just back.
       */
      public void Case04_Focus_IsToldEachTime()
      {
         _lifecycle.Start();
         _lifecycle.GainFocus();
         _lifecycle.GainFocus();

         _ = _events.Should().Equal("focus", "focus");
      }

      [TestMethod]
      /*
       * An error cuts a return short, before the host tells it. The focus stands in for it, and the
       * departures that follow still count.
       */
      public void Case05_ReturnNotTold_LaterDeparturesStillCount()
      {
         _lifecycle.Start();
         _lifecycle.Stop(isReplaced: false);
         _time.Advance(_tooLong);
         _lifecycle.GainFocus();
         _ = _events.Should().Equal("left", "focus", "too late");

         _lifecycle.Stop(isReplaced: false);
         _time.Advance(_tooLong);
         _lifecycle.Start();
         _ = _events.Should().Equal("left", "focus", "too late", "left", "back", "too late");
      }
   }
}
