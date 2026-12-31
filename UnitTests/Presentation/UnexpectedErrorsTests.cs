using System.Windows.Input;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>On a host that an error would end, a command that fails is logged and told, and the app goes on.</summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class UnexpectedErrorsTests
   {
      private const string TEST_USERNAME = nameof(UnexpectedErrorsTests);

      private readonly RecordingLog _log = new();

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         AppServices.Log = _log;
         AppServices.Errors = new UnexpectedErrors();
      }

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * One message for the user, one line in the log. The line says where the error comes from,
       * never its message, which can name a file or a user.
       */
      public void Case01_Command_IsLoggedAndTold(bool isAsync)
      {
         _failingCommand(isAsync).Execute(null);

         _ = ViewModelTestServices.Dialogs.Errors.Should().Equal(Strings.Msg_UnexpectedError);
         string line = _log.Messages.Should().ContainSingle().Which;
         _ = line.Should().StartWith("ERROR A command failed: InvalidOperationException (0x80131509)");
         _ = line.Should().Contain(nameof(_fail)).And.NotContain("secret");
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * WPF and the tests set nothing: the error leaves the command, for the host's own handler,
       * and no bug is hidden from a test.
       */
      public void Case02_WithoutErrors_LeavesTheCommand(bool isAsync)
      {
         AppServices.Errors = null;
         ICommand command = _failingCommand(isAsync);

         Action execute = () => _runOnUiThread(() => command.Execute(null));

         _ = execute.Should().Throw<InvalidOperationException>();
         _ = ViewModelTestServices.Dialogs.Errors.Should().BeEmpty();
         _ = _log.Messages.Should().BeEmpty();
      }

      [TestMethod]
      public async Task Case03_ExecuteAsync_GivesItToTheCaller()
      {
         AsyncRelayCommand command = new(_failAsync);

         _ = await command.Awaiting(c => c.ExecuteAsync(null)).Should().ThrowAsync<InvalidOperationException>();

         _ = ViewModelTestServices.Dialogs.Errors.Should().BeEmpty();
         _ = _log.Messages.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A command that fails again and again under the first message does not pile up others.
       */
      public void Case04_ErrorUnderTheMessage_IsOnlyLogged()
      {
         TaskCompletionSource closed = new();
         ViewModelTestServices.Dialogs.ShowingError = () => closed.Task;
         ICommand command = _failingCommand(isAsync: false);

         command.Execute(null);
         command.Execute(null);
         _ = ViewModelTestServices.Dialogs.Errors.Should().ContainSingle();
         _ = _log.Messages.Should().HaveCount(2);

         closed.SetResult();
         command.Execute(null);
         _ = ViewModelTestServices.Dialogs.Errors.Should().HaveCount(2, "the first message is closed");
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      public void Case05_MessageThatFails_IsLogged_AndTheNextOneIsTold(bool failsLater)
      {
         ViewModelTestServices.Dialogs.ShowingError = () => failsLater ? _failAsync() : throw new InvalidOperationException("secret");
         ICommand command = _failingCommand(isAsync: false);

         command.Execute(null);
         _ = _log.Messages.Should().HaveCount(2);
         _ = _log.Messages[1].Should().StartWith("ERROR Telling an error failed: InvalidOperationException").And.NotContain("secret");

         ViewModelTestServices.Dialogs.ShowingError = null;
         command.Execute(null);
         _ = ViewModelTestServices.Dialogs.Errors.Should().HaveCount(2);
         _ = _log.Messages.Should().HaveCount(3);
      }

      [TestMethod]
      /*
       * Nothing can be saved any more in a file that another program replaced: the text says what
       * to do.
       */
      public void Case06_ReplacedVault_HasItsOwnText()
      {
         RelayCommand command = new(() => throw new ExternalVaultReplacedException());

         command.Execute(null);

         _ = ViewModelTestServices.Dialogs.Errors.Should().Equal(Strings.Msg_VaultReplacedExternally);
      }

      [TestMethod]
      public void Case07_AsyncCommand_IsReadyAgain()
      {
         TaskCompletionSource work = new();
         AsyncRelayCommand command = new(() => work.Task);

         command.Execute(null);
         _ = command.CanExecute(null).Should().BeFalse();
         work.SetException(new InvalidOperationException("secret"));

         _ = command.CanExecute(null).Should().BeTrue();
         _ = ViewModelTestServices.Dialogs.Errors.Should().ContainSingle();
      }

      [TestMethod]
      /*
       * Before the host has dialogs, the log is all there is.
       */
      public void Case08_WithoutDialogs_IsLogged()
      {
         AppServices.Dialogs = null;

         _failingCommand(isAsync: false).Execute(null);

         _ = _log.Messages.Should().ContainSingle();
      }

      [TestMethod]
      /*
       * The QR code of an old password: its command waits for the view, so its error is told too.
       */
      public void Case09_OldPasswordQrCode_ThatFails_IsTold()
      {
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         try
         {
            IDatabase database = UnitTestsHelper.CreateTestDatabase(username: TEST_USERNAME);
            AppServices.Session.StartSession(database);
            ViewModelTestServices.Dialogs.Showing = static _ => _fail();
            PasswordViewModel password = new("2026-12-30", "secret");

            password.ShowQrCodeCommand.Execute(null);

            _ = ViewModelTestServices.Dialogs.Errors.Should().Equal(Strings.Msg_UnexpectedError);
         }
         finally
         {
            ViewModelTestServices.Reset();
            UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         }
      }

      [TestMethod]
      /*
       * The window of a message goes, or never was: the message ends, and the next error is told. One
       * that never ended would keep every later error silent.
       */
      [DataRow(false)]
      [DataRow(true)]
      public void Case10_MessageWithoutItsWindow_Ends_AndTheNextOneIsTold(bool wasShown)
      {
         List<FakeDialogHostView> views = [];
         ViewModelTestServices.Dialogs.ShowingError = () =>
         {
            FakeDialogHostView view = new();
            view.Showing = wasShown ? null : view.Leave;
            views.Add(view);
            MessageBoxViewModel message = new("text", "title", DialogButtons.OK, DialogIcon.Error);
            return DialogRunner.RunAsync(message, view, SessionScope.CaptureForMessage());
         };
         ICommand command = _failingCommand(isAsync: false);
         QueuedSynchronizationContext thread = new();

         thread.Run(() => command.Execute(null));
         if (wasShown)
         {
            views[0].Leave();
         }

         thread.RunPosted();
         thread.Run(() => command.Execute(null));

         _ = ViewModelTestServices.Dialogs.Errors.Should().HaveCount(2);
         _ = views.Should().HaveCount(2);
      }

      [TestMethod]
      /*
       * A timer that fails at each tick would fill the disk: twenty errors in ten seconds are logged,
       * then a line says that it goes on, and nothing more until it stops. Another error, or the same
       * one elsewhere, is logged meanwhile.
       */
      public void Case11_ErrorThatKeepsComing_IsNoLongerLogged_UntilItStops()
      {
         ManualTimeProvider time = new();
         AppServices.Time = time;
         TimeSpan tick = TimeSpan.FromMilliseconds(100);

         for (int i = 0; i < 1000; i++)
         {
            _ = UnexpectedErrors.Log(new InvalidOperationException("secret"), "A timer").Should().BeTrue();
            time.Advance(tick);
         }

         _ = _log.Messages.Should().HaveCount(21);
         _ = _log.Messages.Take(20).Should().OnlyContain(static line => line.StartsWith("ERROR A timer failed: InvalidOperationException", StringComparison.Ordinal));
         _ = _log.Messages[20].Should().Be("ERROR A timer keeps failing: InvalidOperationException (0x80131509). Not logged any more until it stops.");

         _ = UnexpectedErrors.Log(new IOException(), "A timer");
         _ = UnexpectedErrors.Log(new InvalidOperationException(), "The process");
         _ = _log.Messages.Should().HaveCount(23);

         time.Advance(TimeSpan.FromSeconds(10));
         _ = UnexpectedErrors.Log(new InvalidOperationException(), "A timer");
         _ = _log.Messages.Should().HaveCount(24);
      }

      [TestMethod]
      /*
       * A command that something else than the user runs again and again: each message closed would
       * bring the next one, and leave no way out of them.
       */
      public void Case12_ErrorThatKeepsComing_IsNoLongerTold_UntilItStops()
      {
         ManualTimeProvider time = new();
         AppServices.Time = time;
         ICommand command = _failingCommand(isAsync: false);

         for (int i = 0; i < 100; i++)
         {
            command.Execute(null);
         }

         _ = ViewModelTestServices.Dialogs.Errors.Should().HaveCount(20);

         time.Advance(TimeSpan.FromSeconds(10));
         command.Execute(null);
         _ = ViewModelTestServices.Dialogs.Errors.Should().HaveCount(21);
      }

      [TestMethod]
      /*
       * Those that come while a message is up count as well: once closed, it would come back at once.
       */
      public void Case13_ErrorsUnderAMessage_AreNotToldAfterIt()
      {
         AppServices.Time = new ManualTimeProvider();
         TaskCompletionSource read = new();
         ViewModelTestServices.Dialogs.ShowingError = () => read.Task;
         ICommand command = _failingCommand(isAsync: false);
         QueuedSynchronizationContext thread = new();

         for (int i = 0; i < 30; i++)
         {
            thread.Run(() => command.Execute(null));
         }

         _ = ViewModelTestServices.Dialogs.Errors.Should().ContainSingle();

         read.SetResult();
         thread.RunPosted();
         thread.Run(() => command.Execute(null));
         _ = ViewModelTestServices.Dialogs.Errors.Should().ContainSingle();
      }

      private static ICommand _failingCommand(bool isAsync)
         => isAsync ? new AsyncRelayCommand(_failAsync) : new RelayCommand(_fail);

      private static void _fail() => throw new InvalidOperationException("secret");

      private static async Task _failAsync()
      {
         await Task.CompletedTask;
         _fail();
      }

      // What leaves an "async void" is thrown again by the UI thread's context.
      private static void _runOnUiThread(Action action)
      {
         QueuedSynchronizationContext thread = new();
         thread.Run(action);
         thread.RunPosted();
      }
   }
}
