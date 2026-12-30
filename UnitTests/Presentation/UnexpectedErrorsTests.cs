using System.Windows.Input;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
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
         SynchronizationContext? former = SynchronizationContext.Current;
         UiContext context = new();
         SynchronizationContext.SetSynchronizationContext(context);
         try
         {
            action();
         }
         finally
         {
            SynchronizationContext.SetSynchronizationContext(former);
         }

         context.RunPosted();
      }

      private sealed class UiContext : SynchronizationContext
      {
         private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = [];

         public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue((d, state));

         public void RunPosted()
         {
            while (_posted.TryDequeue(out (SendOrPostCallback Callback, object? State) posted))
            {
               posted.Callback(posted.State);
            }
         }
      }
   }
}
