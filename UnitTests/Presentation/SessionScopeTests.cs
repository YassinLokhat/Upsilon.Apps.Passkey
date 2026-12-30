using System.Reflection;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// What is shown over a vault ends with it, however the vault closes, and only then. At the login,
   /// it ends when the user comes back too late.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class SessionScopeTests
   {
      private const string TEST_USERNAME = nameof(SessionScopeTests);
      private const string OTHER_USERNAME = $"{TEST_USERNAME}Other";

      private IDatabase _database = null!;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         _database = UnitTestsHelper.CreateTestDatabase(username: TEST_USERNAME);
         AppServices.Session.StartSession(_database);
      }

      [TestCleanup]
      public void Cleanup()
      {
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
      }

      [TestMethod]
      public void Case01_Logout_EndsIt()
      {
         using SessionScope scope = SessionScope.For(_database);
         _ = scope.HasEnded.Should().BeFalse();
         _ = scope.Token.IsCancellationRequested.Should().BeFalse();

         AppServices.Session.EndSession();

         _ = scope.HasEnded.Should().BeTrue();
         _ = scope.Token.IsCancellationRequested.Should().BeTrue();
      }

      [TestMethod]
      /*
       * As an auto-logout: Core closes the vault on its timer's thread, and the session learns
       * it after.
       */
      public async Task Case02_CloseOnAnotherThread_EndsIt()
      {
         using SessionScope scope = SessionScope.For(_database);

         await Task.Run(_database.Close);

         _ = scope.HasEnded.Should().BeTrue();
         _ = scope.Token.IsCancellationRequested.Should().BeTrue();
      }

      [TestMethod]
      public async Task Case03_Deletion_EndsIt()
      {
         using SessionScope scope = SessionScope.For(_database);

         _ = await AppServices.Session.DeleteVaultAsync(_database);

         _ = scope.HasEnded.Should().BeTrue();
         _ = scope.Token.IsCancellationRequested.Should().BeTrue();
      }

      [TestMethod]
      /*
       * The vault closed just before: nobody will raise its event again.
       */
      public void Case04_TakenAfterTheClose_IsBornEnded()
      {
         _database.Close();

         using SessionScope scope = SessionScope.For(_database);

         _ = scope.HasEnded.Should().BeTrue();
         _ = scope.Token.IsCancellationRequested.Should().BeTrue();
      }

      [TestMethod]
      /*
       * It belongs to one vault: the next one, opened meanwhile, neither revives it nor ends it.
       */
      public void Case05_AnotherVaultOpened_StaysEnded()
      {
         using SessionScope scope = SessionScope.For(_database);
         AppServices.Session.EndSession();
         UnitTestsHelper.ClearTestEnvironment(OTHER_USERNAME);
         IDatabase other = UnitTestsHelper.CreateTestDatabase(username: OTHER_USERNAME);
         AppServices.Session.StartSession(other);

         using SessionScope next = SessionScope.For(other);

         _ = scope.HasEnded.Should().BeTrue();
         _ = next.HasEnded.Should().BeFalse();

         AppServices.Session.EndSession();
         _ = next.HasEnded.Should().BeTrue();
         UnitTestsHelper.ClearTestEnvironment(OTHER_USERNAME);
      }

      [TestMethod]
      /*
       * Whoever used it is done: the vault that closes later finds nothing to tell, and nothing
       * fails inside Core's close.
       */
      public void Case06_Disposed_ThenClosed_DoesNothing()
      {
         SessionScope scope = SessionScope.For(_database);
         CancellationToken token = scope.Token;
         scope.Dispose();

         Action close = _database.Close;

         _ = close.Should().NotThrow();
         _ = token.IsCancellationRequested.Should().BeFalse();
      }

      [TestMethod]
      /*
       * What a host hooked to the token fails: it is logged, without its message, and all who
       * listen after it still learn that the vault closed.
       */
      public void Case07_HostThatFails_StopsNothing()
      {
         RecordingLog log = new();
         AppServices.Log = log;
         using SessionScope scope = SessionScope.For(_database);
         _ = scope.Token.Register(static () => throw new InvalidOperationException("secret"));
         int told = 0;
         _database.DatabaseClosed += (_, _) => told++;

         _database.Close();

         _ = told.Should().Be(1);
         _ = scope.HasEnded.Should().BeTrue();
         _ = log.Messages.Where(static line => line.StartsWith("ERROR", StringComparison.Ordinal)).Should().ContainSingle().Which
            .Should().Contain(nameof(InvalidOperationException)).And.NotContain("secret");
      }

      [TestMethod]
      /*
       * At the login, a view and a question go when the user comes back too late, and only then. A
       * message stays: it may tell what became of the vault that has just closed.
       */
      public void Case08_AtTheLogin_ALateReturnEndsIt_NotAMessage()
      {
         AppServices.Session.EndSession();
         FakeLifecycle lifecycle = new();
         ManualTimeProvider time = _followApp(lifecycle);
         using SessionScope view = SessionScope.Capture();
         using SessionScope message = SessionScope.CaptureForMessage();

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS - 1);
         _ = view.HasEnded.Should().BeFalse();

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);
         _ = view.HasEnded.Should().BeTrue();
         _ = view.Token.IsCancellationRequested.Should().BeTrue();
         _ = message.HasEnded.Should().BeFalse();
      }

      [TestMethod]
      /*
       * Over a vault, everything goes with it, messages included: a late return locks the vault.
       */
      public void Case09_OverAVault_TheLockEndsIt()
      {
         FakeLifecycle lifecycle = new();
         ManualTimeProvider time = _followApp(lifecycle);
         using SessionScope view = SessionScope.Capture();
         using SessionScope message = SessionScope.CaptureForMessage();

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS - 1);
         _ = view.HasEnded.Should().BeFalse();
         _ = message.HasEnded.Should().BeFalse();

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);
         _ = view.HasEnded.Should().BeTrue();
         _ = message.HasEnded.Should().BeTrue();
      }

      [TestMethod]
      /*
       * Core has closed the vault, and the session does not know it yet. Nothing may open over it
       * any more, but the message that says why is shown.
       */
      public void Case10_VaultClosedUnderTheSession_OnlyAMessageIsShown()
      {
         _database.Close();
         _ = AppServices.Session.Database.Should().NotBeNull();

         using SessionScope view = SessionScope.Capture();
         using SessionScope message = SessionScope.CaptureForMessage();

         _ = view.HasEnded.Should().BeTrue();
         _ = view.Token.IsCancellationRequested.Should().BeTrue();
         _ = message.HasEnded.Should().BeFalse();
      }

      [TestMethod]
      /*
       * Whoever used it at the login is done: nothing keeps it, however long the app stays at the
       * login, and a late return changes nothing.
       */
      public void Case11_AtTheLogin_Disposed_IsForgotten()
      {
         AppServices.Session.EndSession();
         FakeLifecycle lifecycle = new();
         ManualTimeProvider time = _followApp(lifecycle);
         FieldInfo listeners = typeof(AppBackground).GetField(nameof(AppBackground.ReturnedLate), BindingFlags.Instance | BindingFlags.NonPublic)!;
         using SessionScope scope = SessionScope.Capture();
         CancellationToken token = scope.Token;
         _ = listeners.GetValue(AppServices.Background).Should().NotBeNull();

         scope.Dispose();

         _ = listeners.GetValue(AppServices.Background).Should().BeNull();
         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);
         _ = token.IsCancellationRequested.Should().BeFalse();
      }

      private static ManualTimeProvider _followApp(FakeLifecycle lifecycle)
      {
         ManualTimeProvider time = new();
         AppServices.Background = new AppBackground(lifecycle, time);
         return time;
      }

      private static void _leaveFor(FakeLifecycle lifecycle, ManualTimeProvider time, int seconds)
      {
         lifecycle.Background();
         time.Advance(TimeSpan.FromSeconds(seconds));
         lifecycle.Resume();
      }
   }
}
