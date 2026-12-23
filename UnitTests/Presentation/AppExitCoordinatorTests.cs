using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The way out of the app (<see cref="AppExitCoordinator"/>), from the login or
   /// after the vault, while an offline leak filter update runs. The update runs
   /// from the start of each case until <see cref="FakeOfflineLeakFilterJob.Finish"/>.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class AppExitCoordinatorTests
   {
      private const string TEST_USERNAME = nameof(AppExitCoordinatorTests);

      private readonly FakeAppExitHost _host = new();
      private readonly FakeOfflineLeakFilterJob _job = new();
      private LoginViewModel _login = null!;
      private AppExitCoordinator _exit = null!;

      [TestInitialize]
      public void Initialize()
      {
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         ViewModelTestServices.InstallLogin(UnitTestsHelper.ComputeDatabaseFileDirectory(TEST_USERNAME));
         _login = new LoginViewModel();
         _exit = new AppExitCoordinator(_host, _login, _job);
         _host.Exit = _exit;
      }

      [TestCleanup]
      public void Cleanup()
      {
         _exit.Dispose();
         _login.Dispose();
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
      }

      [TestMethod]
      /*
       * Without an update, the main view closes at once and nothing is asked. The
       * question changes nothing: the view may still stay open for its own reasons.
      */
      public async Task Case01_NoUpdate_ClosesWithoutAsking()
      {
         _job.Finish();

         await _host.CloseMainViewByUserAsync();

         _ = _host.Log.Should().Equal(FakeAppExitHost.MainViewClosed);
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(0);
         _ = _exit.Phase.Should().Be(AppExitPhase.Running);
         _ = _exit.IsLeaving.Should().BeFalse();
      }

      [TestMethod]
      /*
       * While the update runs, closing the main view asks first. Cancel leaves
       * everything as it was, and the next close asks again.
      */
      public async Task Case02_Cancel_Stays_AndTheNextCloseAsksAgain()
      {
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Cancel;

         await _host.CloseMainViewByUserAsync();

         _ = _host.Log.Should().BeEmpty();
         _ = _exit.Phase.Should().Be(AppExitPhase.Running);
         _ = _job.CancelCount.Should().Be(0);
         _ = _job.ContinueThroughExit.Should().BeFalse();

         await _host.CloseMainViewByUserAsync();

         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(2);
         _ = _host.Log.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * No cancels the update and leaves: the other views close first, then the
       * vault the login half opened, then the clipboard is cleared, all before the
       * main view closes. The vault can be opened again.
      */
      public async Task Case03_No_CancelsTheUpdate_AndLeaves()
      {
         await _openVaultHalfwayAsync();
         int cleared = 0;
         _host.ClosingOtherViews = () =>
         {
            _ = _exit.IsLeaving.Should().BeTrue("a view that closes must not bring the main one back");
            _ = _login.DatabaseOpened.Should().BeTrue("the views go first");
            cleared = ViewModelTestServices.Clipboard.ClearCount;
         };
         _host.MainViewGone = () =>
         {
            _ = _login.DatabaseOpened.Should().BeFalse();
            _ = ViewModelTestServices.Clipboard.ClearCount.Should().BeGreaterThan(cleared);
         };
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;

         await _host.CloseMainViewByUserAsync();

         _ = _host.Log.Should().Equal(FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewClosed);
         _ = _exit.Phase.Should().Be(AppExitPhase.Exiting);
         _ = _job.CancelCount.Should().Be(1);
         _ = _job.ContinueThroughExit.Should().BeFalse();
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(1);

         using LoginViewModel next = new();
         await next.SubmitUsernameAsync(TEST_USERNAME);
         _ = next.DatabaseOpened.Should().BeTrue("the exit released the vault");
         next.Reset();
      }

      [TestMethod]
      /*
       * Yes lets the update finish without a view: the vault half opened and the
       * clipboard do not wait for it. Until it ends, the hidden main view cannot
       * close and nothing is asked again. The app ends with it, once.
      */
      public async Task Case04_Yes_HidesTheMainView_ThenShutsDownWithTheUpdate()
      {
         await _openVaultHalfwayAsync();
         int cleared = ViewModelTestServices.Clipboard.ClearCount;
         _host.MainViewGone = () =>
         {
            _ = _login.DatabaseOpened.Should().BeFalse();
            _ = ViewModelTestServices.Clipboard.ClearCount.Should().BeGreaterThan(cleared);
         };
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;

         await _host.CloseMainViewByUserAsync();

         _ = _host.Log.Should().Equal(FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewHidden);
         _ = _exit.Phase.Should().Be(AppExitPhase.ContinuingInBackground);
         _ = _exit.IsLeaving.Should().BeTrue();
         _ = _job.ContinueThroughExit.Should().BeTrue();
         _ = _job.CancelCount.Should().Be(0);

         await _host.CloseMainViewByUserAsync();
         _job.RaiseBusyChanged();

         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(1);
         _ = _host.Log.Should().HaveCount(2, "the update still runs");

         _job.Finish();
         _job.RaiseBusyChanged();

         _ = _host.Log.Should().Equal(
            FakeAppExitHost.OtherViewsClosed,
            FakeAppExitHost.MainViewHidden,
            FakeAppExitHost.ShutDown);
         _ = _exit.OnMainClosing().Should().BeTrue("the shutdown closes the hidden view");
      }

      [TestMethod]
      /*
       * The update ends on its own thread: the app shuts down from the UI thread,
       * once, whatever the update raises meanwhile.
      */
      public void Case05_UpdateEndsOnItsThread_ShutsDownFromTheUiThread()
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         _exit.ExitAfterVault(VaultEnd.ExitContinueUpdate);

         _job.Finish();
         _job.RaiseBusyChanged();

         _ = _host.Log.Should().NotContain(FakeAppExitHost.ShutDown);

         ui.RunPending();

         _ = _host.Log.Should().ContainSingle(x => x == FakeAppExitHost.ShutDown);
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The update ends while the views go away, before or after the coordinator
       * listens for its end: the app does not wait for an end already past, and
       * shuts down once.
      */
      public void Case06_UpdateEndsWhileTheViewsGo_ShutsDownOnce(bool beforeTheMainView)
      {
         if (beforeTheMainView)
         {
            _host.ClosingOtherViews = _job.Finish;
         }
         else
         {
            _host.MainViewGone = _job.Finish;
         }

         _exit.ExitAfterVault(VaultEnd.ExitContinueUpdate);

         _ = _host.Log.Should().Equal(
            FakeAppExitHost.OtherViewsClosed,
            FakeAppExitHost.MainViewHidden,
            FakeAppExitHost.ShutDown);
      }

      [TestMethod]
      [DataRow((int)DialogResult.Yes)]
      [DataRow((int)DialogResult.No)]
      /*
       * The update ends while the user is asked: Yes and No both just exit, with
       * nothing to wait for nor to cancel.
      */
      public async Task Case07_UpdateOverDuringThePrompt_JustExits(int answer)
      {
         ViewModelTestServices.Dialogs.ConfirmAnswer = (DialogResult)answer;
         ViewModelTestServices.Dialogs.Confirming = _job.Finish;

         await _host.CloseMainViewByUserAsync();

         _ = _host.Log.Should().Equal(FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewClosed);
         _ = _exit.Phase.Should().Be(AppExitPhase.Exiting);
         _ = _job.CancelCount.Should().Be(0);
         _ = _job.ContinueThroughExit.Should().BeFalse();
      }

      [TestMethod]
      [DataRow((int)VaultEnd.Exit, (int)AppExitPhase.Exiting, 0)]
      [DataRow((int)VaultEnd.ExitContinueUpdate, (int)AppExitPhase.ContinuingInBackground, 0)]
      [DataRow((int)VaultEnd.ExitCancelUpdate, (int)AppExitPhase.Exiting, 1)]
      [DataRow((int)VaultEnd.Logout, (int)AppExitPhase.Running, 0)]
      [DataRow((int)VaultEnd.SessionEnded, (int)AppExitPhase.Running, 0)]
      /*
       * After the vault, the app does what the vault ended with, and never asks
       * again: the vault did. An update the vault did not know of (Exit) does not
       * hold the main view back. A return to the login changes nothing.
      */
      public void Case08_AfterTheVault_FollowsItsEnd_WithoutAsking(int end, int phase, int cancelled)
      {
         _exit.ExitAfterVault((VaultEnd)end);

         string[] expected = (AppExitPhase)phase switch
         {
            AppExitPhase.Exiting => [FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewClosed],
            AppExitPhase.ContinuingInBackground => [FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewHidden],
            _ => [],
         };
         _ = _host.Log.Should().Equal(expected);
         _ = _exit.Phase.Should().Be((AppExitPhase)phase);
         _ = _job.CancelCount.Should().Be(cancelled);
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * The vault let the update finish, and it did before the app leaves: the
       * main view closes, nothing is left to wait for.
      */
      public void Case09_UpdateOverAfterTheVault_JustExits()
      {
         _job.Finish();

         _exit.ExitAfterVault(VaultEnd.ExitContinueUpdate);

         _ = _host.Log.Should().Equal(FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewClosed);
         _ = _exit.Phase.Should().Be(AppExitPhase.Exiting);
         _ = _job.ContinueThroughExit.Should().BeFalse();
      }

      [TestMethod]
      /*
       * A second close while the user is asked is refused without a second
       * question, even once the update ended: the prompt still needs its answer.
      */
      public async Task Case10_CloseDuringThePrompt_IsRefused_WithoutAskingAgain()
      {
         Task? second = null;
         ViewModelTestServices.Dialogs.Confirming = () =>
         {
            _ = _exit.Phase.Should().Be(AppExitPhase.Prompting);
            _job.Finish();
            second = _host.CloseMainViewByUserAsync();
         };

         await _host.CloseMainViewByUserAsync();
         await second!;

         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(1);
         _ = _host.Log.Should().BeEmpty();
         _ = _exit.Phase.Should().Be(AppExitPhase.Running);
      }

      [TestMethod]
      /*
       * The prompt cannot be shown (it fails, or the host has no dialogs): the app
       * stays and the next close asks again, rather than refusing for ever.
      */
      public async Task Case11_PromptFails_TheNextCloseAsksAgain()
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.Confirming = static () => throw new InvalidOperationException("prompt");
         Func<Task> close = _host.CloseMainViewByUserAsync;

         _ = await close.Should().ThrowAsync<InvalidOperationException>().WithMessage("prompt");
         _ = _exit.Phase.Should().Be(AppExitPhase.Running);

         AppServices.Dialogs = null;
         _ = await close.Should().ThrowAsync<InvalidOperationException>().WithMessage("No dialog service registered.");
         _ = _exit.Phase.Should().Be(AppExitPhase.Running);
         _ = _host.Log.Should().BeEmpty();

         AppServices.Dialogs = dialogs;
         dialogs.Confirming = null;
         dialogs.ConfirmAnswer = DialogResult.No;
         await close();

         _ = _exit.Phase.Should().Be(AppExitPhase.Exiting);
      }

      [TestMethod]
      /*
       * The main view closed without its consent while the user was asked (Windows
       * signs out): the answer changes nothing, nor does what comes later.
      */
      public async Task Case12_DisposedDuringThePrompt_IgnoresTheAnswer()
      {
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         ViewModelTestServices.Dialogs.Confirming = _exit.Dispose;

         await _exit.RequestExitAsync();
         await _exit.RequestExitAsync();
         _exit.ExitAfterVault(VaultEnd.ExitCancelUpdate);

         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(1);
         _ = _host.Log.Should().BeEmpty();
         _ = _job.CancelCount.Should().Be(0, "the end of the process does it");
         _ = _exit.IsLeaving.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The hidden main view closed before the update ended (Windows signs out):
       * the app already ends, and is not shut down again.
      */
      public void Case13_DisposedInTheBackground_DoesNotShutDownAgain()
      {
         _exit.ExitAfterVault(VaultEnd.ExitContinueUpdate);

         _exit.Dispose();
         _job.Finish();

         _ = _host.Log.Should().Equal(FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewHidden);
      }

      [TestMethod]
      /*
       * A login still running when the user was asked opened its vault over the
       * prompt, and the user exits from there: the vault's answer stands, and the
       * app leaves once.
      */
      public async Task Case14_VaultExitsOverThePrompt_WinsOverTheAnswer()
      {
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         ViewModelTestServices.Dialogs.Confirming = () => _exit.ExitAfterVault(VaultEnd.ExitCancelUpdate);

         await _host.CloseMainViewByUserAsync();

         _ = _host.Log.Should().Equal(FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewClosed);
         _ = _exit.Phase.Should().Be(AppExitPhase.Exiting);
         _ = _job.CancelCount.Should().Be(1);
         _ = _job.ContinueThroughExit.Should().BeFalse();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * An update that fails to cancel, or a view that fails to close, keeps nothing
       * back: the session still open is closed, the clipboard cleared and the main
       * view closed. The failure is reported after that.
      */
      public void Case15_AStepFails_StillEndsTheSession_AndLeaves(bool updateFails)
      {
         IDatabase database = _startSession();
         int cleared = ViewModelTestServices.Clipboard.ClearCount;
         Action fail = static () => throw new InvalidOperationException("step");
         if (updateFails)
         {
            _job.Cancelling = fail;
         }
         else
         {
            _host.ClosingOtherViews = fail;
         }

         Action leave = () => _exit.ExitAfterVault(VaultEnd.ExitCancelUpdate);

         _ = leave.Should().Throw<InvalidOperationException>().WithMessage("step");
         _ = AppServices.Session.Database.Should().BeNull();
         _ = database.User.Should().BeNull();
         _ = ViewModelTestServices.Clipboard.ClearCount.Should().BeGreaterThan(cleared);
         _ = _host.Log.Should().Equal(FakeAppExitHost.OtherViewsClosed, FakeAppExitHost.MainViewClosed);
      }

      [TestMethod]
      [DataRow(true, true)]
      [DataRow(true, false)]
      [DataRow(false, true)]
      [DataRow(false, false)]
      /*
       * The process ends: the session is closed and the clipboard cleared first,
       * then the update gets 30 seconds when the user let it finish, else it is
       * cancelled and gets 15. One that still runs after that is logged.
      */
      public void Case16_ProcessExit_EndsTheSession_ThenWaitsForTheUpdate(bool continues, bool endsInTime)
      {
         RecordingLog log = new();
         AppServices.Log = log;
         IDatabase database = _startSession();
         int cleared = ViewModelTestServices.Clipboard.ClearCount;
         _job.ContinueThroughExit = continues;
         _job.Waiting = () =>
         {
            _ = database.User.Should().BeNull("the wait can be long");
            _ = ViewModelTestServices.Clipboard.ClearCount.Should().BeGreaterThan(cleared);
            if (endsInTime)
            {
               _job.Finish();
            }
         };

         AppExitCoordinator.OnProcessExit(_job);

         _ = AppServices.Session.Database.Should().BeNull();
         _ = _job.LastTimeout.Should().Be(TimeSpan.FromSeconds(continues ? 30 : 15));
         _ = _job.CancelCount.Should().Be(continues ? 0 : 1);
         _ = log.Messages.Count(static m => m.StartsWith("WARN Offline leak filter", StringComparison.Ordinal)).Should().Be(endsInTime ? 0 : 1);
      }

      [TestMethod]
      /*
       * Without a job of its own, the coordinator follows the app's update service,
       * idle here, and resets its flag on a plain exit.
      */
      public void Case17_DefaultJob_IsTheUpdateService()
      {
         AppServices.OfflineLeakFilterUpdate.ContinueThroughExit = true;
         using AppExitCoordinator exit = new(_host, _login);
         _host.Exit = exit;

         _ = exit.OnMainClosing().Should().BeTrue();
         exit.ExitAfterVault(VaultEnd.Exit);

         _ = AppServices.OfflineLeakFilterUpdate.ContinueThroughExit.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The coordinator needs its host, its login and the UI thread: without a
       * dispatcher, the end of the update would shut the app down from its thread.
      */
      public void Case18_MissingParts_AreRefused()
      {
         Action withoutHost = () => new AppExitCoordinator(null!, _login, _job).Dispose();
         Action withoutLogin = () => new AppExitCoordinator(_host, null!, _job).Dispose();
         Action withoutJob = static () => AppExitCoordinator.OnProcessExit(null!);

         _ = withoutHost.Should().Throw<ArgumentNullException>();
         _ = withoutLogin.Should().Throw<ArgumentNullException>();
         _ = withoutJob.Should().Throw<ArgumentNullException>();

         AppServices.Ui = null;
         Action withoutDispatcher = () => new AppExitCoordinator(_host, _login, _job).Dispose();

         _ = withoutDispatcher.Should().Throw<InvalidOperationException>();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * Another program holds the clipboard as the process ends, or did until just
       * before. Right after a refusal, the end of the session and the exit do not try
       * again. The clock stands still here, as when there is no update to wait for: the
       * exit still tries one last time at its very end, so that the copy does not
       * outlive the app.
      */
      public void Case19_ProcessExit_TriesTheClearOneLastTime(bool refusedBefore)
      {
         FakeClipboardPlatform platform = new();
         ClipboardService clipboard = new(platform, new ManualTimeProvider());
         AppServices.Clipboard = clipboard;
         _ = _startSession();
         clipboard.SetText("secret", TimeSpan.FromSeconds(30));
         platform.IsHeld = true;
         if (refusedBefore)
         {
            clipboard.ClearIfStillOwned();
            platform.IsHeld = false;
         }

         _job.Waiting = () =>
         {
            _ = platform.ClearCount.Should().Be(1);
            platform.IsHeld = false;
         };

         AppExitCoordinator.OnProcessExit(_job);

         _ = platform.ClearCount.Should().Be(2);
         _ = platform.Content.Should().BeNull();
      }

      private async Task _openVaultHalfwayAsync()
      {
         UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TEST_USERNAME).Close();
         await _login.SubmitUsernameAsync(TEST_USERNAME);
         _ = _login.DatabaseOpened.Should().BeTrue();
      }

      private static IDatabase _startSession()
      {
         IDatabase database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TEST_USERNAME);
         AppServices.Session.StartSession(database);
         return database;
      }
   }
}
