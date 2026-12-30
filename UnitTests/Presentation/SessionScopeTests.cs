using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>What is shown over a vault ends with it, however the vault closes, and only then.</summary>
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
   }
}
