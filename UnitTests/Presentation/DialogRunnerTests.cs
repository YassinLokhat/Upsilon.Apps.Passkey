using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// A dialog on a host whose views do not block (<see cref="DialogRunner"/>): whatever ends it, and
   /// whenever, its view closes once, its ViewModel is released once, and the caller goes on.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class DialogRunnerTests
   {
      private const string TEST_USERNAME = nameof(DialogRunnerTests);
      private const string ANSWER = "answer";

      private readonly FakeDialogViewModel _viewModel = new();
      private readonly FakeDialogHostView _view = new();
      private readonly RecordingLog _log = new();
      private readonly QueuedUiDispatcher _ui = new();

      private IDatabase? _database;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         AppServices.Log = _log;
         AppServices.Ui = _ui;
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
      }

      [TestCleanup]
      public void Cleanup()
      {
         ViewModelTestServices.Reset();
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         if (_database is not null)
         {
            UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         }
      }

      [TestMethod]
      /*
       * The ViewModel is done: the view closes at once, before CloseRequested returns, and the
       * caller gets the answer. Nobody waits for the view to say that it is gone.
       */
      public async Task Case01_Answer_ClosesTheView_AndIsGiven()
      {
         Task<string?> dialog = _run();
         _ = _view.IsShown.Should().BeTrue();
         _ = dialog.IsCompleted.Should().BeFalse();
         bool isShownWhenReleased = true;
         _viewModel.Releasing = () => isShownWhenReleased = _view.IsShown;

         _viewModel.Answer(ANSWER);

         _assertOver();
         _ = isShownWhenReleased.Should().BeFalse("what is typed in the view goes with it, first");
         _ = (await dialog).Should().Be(ANSWER);
      }

      [TestMethod]
      /*
       * The user leaves it, or its window is lost: the result is the one that the ViewModel has then.
       */
      public async Task Case02_Left_GivesTheResultAsItIs()
      {
         Task<string?> dialog = _run();

         _viewModel.Result = "as it is";
         _view.Leave();

         _assertOver();
         _ = (await dialog).Should().Be("as it is");
      }

      [TestMethod]
      /*
       * A dialog given up before it is shown never is, and its ViewModel is released all the same.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case03_EndedBefore_IsNotShown(bool isVaultClosed)
      {
         using CancellationTokenSource cancelled = new();
         using SessionScope scope = isVaultClosed ? SessionScope.For(_openVault()) : SessionScope.Capture();
         if (isVaultClosed)
         {
            _database!.Close();
         }
         else
         {
            await cancelled.CancelAsync();
         }

         string? result = await DialogRunner.RunAsync(_viewModel, _view, scope, cancelled.Token);
         _ui.RunPending();

         _ = result.Should().BeNull();
         _ = _view.ShowCount.Should().Be(0);
         _ = _view.CloseCount.Should().Be(0);
         _assertReleased();
      }

      [TestMethod]
      /*
       * The vault closes on Core's own thread, which must not wait for the screen: the view closes
       * in the next turn of the UI thread. The answer that comes in between does not count.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case04_VaultClosedOnAnotherThread_EndsIt(bool isAnswered)
      {
         using SessionScope scope = SessionScope.For(_openVault());
         Task<string?> dialog = DialogRunner.RunAsync(_viewModel, _view, scope);

         await Task.Run(_database!.Close);
         _ = _view.IsShown.Should().BeTrue("the thread that closes the vault only posts");
         if (isAnswered)
         {
            _viewModel.Answer(ANSWER);
         }

         _ui.RunPending();

         _assertOver();
         _ = (await dialog).Should().BeNull("nothing may be applied to a closed vault");
      }

      [TestMethod]
      /*
       * The same for a request that is cancelled, from any thread.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case05_Cancelled_EndsIt(bool isAnswered)
      {
         using CancellationTokenSource cancelled = new();
         Task<string?> dialog = _run(cancelled.Token);

         await Task.Run(cancelled.Cancel);
         _ = _view.IsShown.Should().BeTrue();
         if (isAnswered)
         {
            _viewModel.Answer(ANSWER);
         }

         _ui.RunPending();

         _assertOver();
         _ = (await dialog).Should().BeNull();
      }

      [TestMethod]
      /*
       * Answered, then its vault closed before the caller went on: the answer is lost, as nothing may
       * be applied any more.
       */
      public async Task Case06_VaultClosedAfterTheAnswer_GivesNothing()
      {
         using SessionScope scope = SessionScope.For(_openVault());
         _viewModel.Releasing = _database!.Close;
         Task<string?> dialog = DialogRunner.RunAsync(_viewModel, _view, scope);

         _viewModel.Answer(ANSWER);

         _assertOver();
         _ = (await dialog).Should().BeNull();
      }

      [TestMethod]
      /*
       * A view cannot be closed while it is being shown: what comes then waits for it.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case07_EndedWhileShown_ClosesRightAfter(bool isAnswered)
      {
         int closesWhileShown = -1;
         _view.Showing = () =>
         {
            if (isAnswered)
            {
               _viewModel.Answer(ANSWER);
            }
            else
            {
               _view.Leave();
            }

            closesWhileShown = _view.CloseCount;
         };

         Task<string?> dialog = _run();

         _ = closesWhileShown.Should().Be(0);
         _assertOver();
         _ = (await dialog).Should().Be(isAnswered ? ANSWER : null);
      }

      [TestMethod]
      /*
       * The view could not even be shown: the caller learns it, and nothing keeps the ViewModel.
       */
      public async Task Case08_ShowThatFails_IsGivenToTheCaller()
      {
         _view.Showing = static () => throw new InvalidOperationException("broken view");

         _ = await FluentActions.Awaiting(() => _run()).Should().ThrowAsync<InvalidOperationException>();

         _ = _view.CloseCount.Should().Be(0);
         _assertReleased();
      }

      [TestMethod]
      /*
       * Other ends, while the view closes and after: the first one counts, and nothing closes twice.
       */
      public async Task Case09_SeveralEnds_CountAsOne()
      {
         _view.Closing = _view.Leave;
         Task<string?> dialog = _run();

         _viewModel.Answer(ANSWER);
         _view.Leave();
         _ui.RunPending();

         _assertOver();
         _ = (await dialog).Should().Be(ANSWER);
      }

      [TestMethod]
      /*
       * The end may run inside the close of a vault: a view or a ViewModel that fails is logged,
       * without its message, and stops nothing.
       */
      [DataRow(true, false)]
      [DataRow(false, true)]
      [DataRow(true, true)]
      public async Task Case10_CloseThatFails_IsLogged_AndGivesTheAnswer(bool isViewBroken, bool isViewModelBroken)
      {
         _view.Closing = isViewBroken ? static () => throw new InvalidOperationException("secret") : null;
         _viewModel.Releasing = isViewModelBroken ? static () => throw new InvalidOperationException("secret") : null;
         Task<string?> dialog = _run();

         _ = _viewModel.Invoking(static x => x.Answer(ANSWER)).Should().NotThrow();

         _ = (await dialog).Should().Be(ANSWER);
         _ = _view.CloseCount.Should().Be(1);
         _assertReleased();
         _ = _log.Messages.Should().HaveCount(isViewBroken && isViewModelBroken ? 2 : 1)
            .And.OnlyContain(static line => line.StartsWith("ERROR", StringComparison.Ordinal)
               && line.Contains(nameof(InvalidOperationException), StringComparison.Ordinal)
               && !line.Contains("secret", StringComparison.Ordinal));
      }

      [TestMethod]
      /*
       * The texts that the ViewModel made follow the language while they are on screen, and only then.
       */
      public void Case11_LanguageChanged_ReachesTheViewModel_WhileItIsShown()
      {
         _ = _run();

         _ = LocalizationService.Apply("fr");
         _ = _viewModel.LanguageChanges.Should().Be(1);

         _viewModel.Answer(ANSWER);
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         _ = _viewModel.LanguageChanges.Should().Be(1);
      }

      [TestMethod]
      /*
       * Without the UI thread, a vault would close the view from its own: refused, rather than shown.
       */
      public async Task Case12_WithoutTheUiThread_IsRefused()
      {
         AppServices.Ui = null;

         _ = await FluentActions.Awaiting(() => _run()).Should().ThrowAsync<InvalidOperationException>();

         _ = _view.ShowCount.Should().Be(0);
         _assertReleased();
      }

      [TestMethod]
      /*
       * The caller goes on in a turn of its own: the ViewModel first finishes what it was doing when
       * it asked to close.
       */
      public async Task Case13_Caller_GoesOnInItsOwnTurn()
      {
         QueuedSynchronizationContext thread = new();
         Task<string?> dialog = null!;
         thread.Run(() => dialog = _run());

         bool isInside = true;
         thread.Run(() =>
         {
            _viewModel.Answer(ANSWER);
            isInside = dialog.IsCompleted;
         });
         _assertOver();
         _ = isInside.Should().BeFalse();

         thread.RunPosted();
         _ = dialog.IsCompleted.Should().BeTrue();
         _ = (await dialog).Should().Be(ANSWER);
      }

      [TestMethod]
      /*
       * The vault closed before its settings were built: they ask to close while nobody listens yet,
       * and are not shown rather than offer to create a vault.
       */
      public async Task Case14_SettingsOfAClosedVault_AreNotShown()
      {
         IDatabase database = _openVault();
         AppServices.Session.StartSession(database);
         UserSettingsAccess access = ViewModelTestServices.GetSettingsAccess();
         using SessionScope scope = SessionScope.Capture();
         database.Close();
         using UserSettingsViewModel settings = new(access);

         bool result = await DialogRunner.RunAsync(settings, _view, scope);

         _ = result.Should().BeFalse();
         _ = _view.ShowCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * The user answers while another thread gives the request up, two thousand times: whichever
       * comes first, one close, one release, nobody left listening, and no answer when it came last.
       */
      public async Task Case15_AnswerAgainstACancellation_EndsOnce()
      {
         for (int round = 0; round < 2000; round++)
         {
            FakeDialogViewModel viewModel = new();
            FakeDialogHostView view = new();
            using CancellationTokenSource cancelled = new();
            using SessionScope scope = SessionScope.Capture();
            using Barrier start = new(2);
            Task cancelling = Task.Factory.StartNew(
               () =>
               {
                  start.SignalAndWait();
                  cancelled.Cancel();
               },
               CancellationToken.None,
               TaskCreationOptions.LongRunning,
               TaskScheduler.Default);

            start.SignalAndWait();
            Task<string?> dialog = DialogRunner.RunAsync(viewModel, view, scope, cancelled.Token);
            bool isGivenUp = cancelled.IsCancellationRequested;
            viewModel.Answer(ANSWER);
            _ui.RunPending();
            string? result = await dialog;
            await cancelling;
            _ui.RunPending();

            _ = view.CloseCount.Should().Be(view.ShowCount);
            _ = view.IsShown.Should().BeFalse();
            _ = viewModel.ClosedCount.Should().Be(1);
            _ = viewModel.HasListener.Should().BeFalse();
            _ = view.HasListener.Should().BeFalse();
            _ = result.Should().BeOneOf(isGivenUp ? [null] : [ANSWER, null]);
         }
      }

      private Task<string?> _run(CancellationToken cancellationToken = default)
         => DialogRunner.RunAsync(_viewModel, _view, SessionScope.Capture(), cancellationToken);

      private IDatabase _openVault()
      {
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         _database = UnitTestsHelper.CreateTestDatabase(username: TEST_USERNAME);
         return _database;
      }

      private void _assertOver()
      {
         _ = _view.ShowCount.Should().Be(1);
         _ = _view.CloseCount.Should().Be(1);
         _ = _view.IsShown.Should().BeFalse();
         _assertReleased();
      }

      private void _assertReleased()
      {
         _ = _viewModel.ClosedCount.Should().Be(1);
         _ = _viewModel.HasListener.Should().BeFalse();
         _ = _view.HasListener.Should().BeFalse();
      }
   }
}
