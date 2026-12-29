using System.Collections.Concurrent;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class SessionServiceTests
   {
      private const string _secretPath = @"C:\secret\vault-of-alice.pku";
      private const string CONFLICT_LABEL = "(conflict 2026-12-23 12-00-00).pku";

      private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

      [TestInitialize]
      public void Initialize()
      {
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         AppServices.Reset();
         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Clipboard = new FakeClipboardService();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
      }

      [TestCleanup]
      public void Cleanup()
      {
         AppServices.Reset();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void ErrorText_NeverExposesExceptionMessage()
      {
         Exception[] errors =
         [
            new UnauthorizedAccessException(_secretPath),
            new IOException(_secretPath),
            new CorruptedSourceException(_secretPath),
            new InvalidOperationException(_secretPath),
            new VaultFolderException(_secretPath, new IOException(_secretPath)),
            new VaultFullException(_secretPath),
            new ExternalVaultReplacedException(_secretPath),
         ];

         foreach (Exception error in errors)
         {
            _ = ErrorText.Describe(error).Should().NotContain("secret").And.NotBeNullOrWhiteSpace();
            _ = ErrorText.ForLog(error).Should().NotContain("secret").And.StartWith(error.GetType().Name);
         }

         _ = ErrorText.Describe(new UnauthorizedAccessException()).Should().Be(Strings.Error_AccessDenied);
         _ = ErrorText.Describe(new IOException()).Should().Be(Strings.Error_FileAccess);
         _ = ErrorText.Describe(new CorruptedSourceException("x")).Should().Be(Strings.Error_InvalidVault);
         _ = ErrorText.Describe(new InvalidOperationException()).Should().Be(Strings.Error_Unexpected);
         _ = ErrorText.Describe(new VaultFullException()).Should().Be(Strings.Error_VaultFull, "the user can make room");
         _ = ErrorText.Describe(new ExternalVaultReplacedException()).Should().Be(Strings.Error_VaultReplaced);
      }

      [TestMethod]
      public void AlertSummary_Empty_HasNoCountAndAllGroups()
      {
         AlertSummary summary = AlertSummary.Empty;

         _ = summary.TotalCount.Should().Be(0);
         _ = summary.OrderedGroups.Select(x => x.Group).Should().Equal(Enum.GetValues<AlertGroup>());
      }

      [TestMethod]
      public void AlertSummary_CountsHostIssuesAndPutsNonEmptyGroupsFirst()
      {
         AlertSummary summary = AlertSummary.From(
         [
            new HostSecuritySettingsAlert(HostSecurityIssue.IdleLoginDisabled | HostSecurityIssue.OfflineLeakFilterUnavailable),
         ]);

         _ = summary.TotalCount.Should().Be(2);
         _ = summary.Severity.Should().Be(AlertSeverity.Warning);
         _ = summary[AlertGroup.SecuritySettings].Count.Should().Be(2);
         _ = summary.OrderedGroups[0].Group.Should().Be(AlertGroup.SecuritySettings);
         _ = summary.OrderedGroups.Skip(1).Should().OnlyContain(x => x.Count == 0);
      }

      [TestMethod]
      public void ThemeCode_KnownOrSystem()
      {
         _ = ThemePreferences.GetCodeOrDefault("dark").Should().Be(ThemePreferences.DarkCode);
         _ = ThemePreferences.GetCodeOrDefault(" LIGHT ").Should().Be(ThemePreferences.LightCode);
         _ = ThemePreferences.GetCodeOrDefault(string.Empty).Should().Be(ThemePreferences.SystemCode, "a vault without a theme of its own follows Windows");
         _ = ThemePreferences.GetCodeOrDefault("bogus").Should().Be(ThemePreferences.SystemCode);
         _ = ThemePreferences.GetOptionOrDefault(" dark ").Code.Should().Be(ThemePreferences.DarkCode);
      }

      [TestMethod]
      public async Task WriteBack_ConflictAndFailure_ReportLocalizedPathFreeMessages()
      {
         using SessionService session = new();
         List<VaultWriteBackEventArgs> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e);

         FakeVaultSource conflict = new(VaultWriteBackResult.Conflict) { ConflictLabel = CONFLICT_LABEL };
         FakeVaultSource failing = new(new IOException(_secretPath));
         FakeVaultSource written = new(VaultWriteBackResult.Written);

         foreach (FakeVaultSource source in new[] { conflict, failing, written })
         {
            IDatabase database = _createDatabase();
            session.TrackVaultSource(database, source);
            database.Close();
         }

         _ = (await session.FlushWriteBacksAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();

         _ = reports.Should().HaveCount(2);
         _ = reports[0].Result.Should().Be(VaultWriteBackResult.Conflict);
         _ = reports[0].Message.Should().Be(Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL));
         _ = reports[1].Result.Should().Be(VaultWriteBackResult.Failed);
         _ = reports[1].Message.Should().Be(Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FileAccess));
         _ = new[] { conflict, failing, written }.Should().OnlyContain(x => x.WriteCount == 1 && x.Disposed);
      }

      [TestMethod]
      public async Task WriteBack_RunsOneAtATimeInCloseOrder()
      {
         using SessionService session = new();
         TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
         List<string> order = [];
         FakeVaultSource first = new(VaultWriteBackResult.Written) { Gate = gate.Task, OnWrite = () => order.Add("first") };
         FakeVaultSource second = new(VaultWriteBackResult.Written) { OnWrite = () => order.Add("second") };

         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, first);
         database.Close();
         database = _createDatabase();
         session.TrackVaultSource(database, second);
         database.Close();

         _ = (await session.FlushWriteBacksAsync(TimeSpan.FromMilliseconds(100))).Should().BeFalse();
         _ = second.WriteCount.Should().Be(0);

         gate.SetResult();
         _ = (await session.FlushWriteBacksAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();
         _ = order.Should().Equal("first", "second");
      }

      [TestMethod]
      public async Task SourceOperation_WaitsForThePreviousSessionWriteBack()
      {
         using SessionService session = new();
         TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
         List<string> order = [];
         FakeVaultSource closing = new(VaultWriteBackResult.Written) { Gate = gate.Task, OnWrite = () => order.Add("write-back") };

         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, closing);
         database.Close();

         Task<int> checkout = session.RunSourceOperationAsync(() =>
         {
            order.Add("checkout");
            return Task.FromResult(42);
         });

         _ = checkout.IsCompleted.Should().BeFalse();
         gate.SetResult();
         _ = (await checkout).Should().Be(42);
         _ = order.Should().Equal("write-back", "checkout");
      }

      [TestMethod]
      public async Task SourceOperation_Failure_ReachesTheCaller_AndDoesNotBlockTheQueue()
      {
         using SessionService session = new();

         Func<Task> failing = () => session.RunSourceOperationAsync<int>(() => throw new IOException("checkout"));

         _ = await failing.Should().ThrowAsync<IOException>();
         _ = (await session.RunSourceOperationAsync(() => Task.FromResult(1))).Should().Be(1);
      }

      [TestMethod]
      public void Session_EndIsIdempotent_AndCopiedSecretsAreRemembered()
      {
         FakeClipboardService clipboard = (FakeClipboardService)AppServices.Clipboard!;
         using SessionService session = new();
         int changes = 0;
         session.SessionChanged += (_, _) => changes++;

         IDatabase database = _createDatabase();
         session.StartSession(database);
         _ = session.Database.Should().BeSameAs(database);

         Action copy = () => clipboard.RaiseSecretCopied("copied-secret");
         _ = copy.Should().NotThrow();

         session.EndSession();
         session.EndSession();

         _ = session.Database.Should().BeNull();
         _ = changes.Should().Be(2);
         _ = copy.Should().NotThrow();
      }

      [TestMethod]
      /*
       * What was copied with no vault open, in the generator or in a field, keeps its
       * own delay when a vault opens. The end of a session clears it at once.
      */
      public void Session_Start_LeavesAnEarlierCopyToItsDelay()
      {
         FakeClipboardService clipboard = (FakeClipboardService)AppServices.Clipboard!;
         using SessionService session = new();

         session.StartSession(_createDatabase());

         _ = clipboard.ClearCount.Should().Be(0);

         session.EndSession();

         _ = clipboard.ClearCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * A vault that opens while another one is open takes its place: the first one
       * closes, and what was copied from it is cleared at once.
      */
      public void Session_StartOverAnother_EndsTheFirst()
      {
         UnitTestsHelper.ClearTestEnvironment();
         FakeClipboardService clipboard = (FakeClipboardService)AppServices.Clipboard!;
         using SessionService session = new();
         IDatabase first = _createDatabase();
         IDatabase second = UnitTestsHelper.CreateTestDatabase();
         session.StartSession(first);

         session.StartSession(second);

         _ = first.User.Should().BeNull();
         _ = clipboard.ClearCount.Should().Be(1);
         _ = session.Database.Should().BeSameAs(second);

         session.EndSession();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * What fails on the way, the clipboard here, does not keep the vault open: the
       * session ends as usual, then the failure is thrown.
      */
      public void Session_End_ClosesTheVault_EvenWhenTheClipboardFails()
      {
         FakeClipboardService clipboard = (FakeClipboardService)AppServices.Clipboard!;
         using SessionService session = new();
         IDatabase database = _createDatabase();
         session.StartSession(database);
         int changes = 0;
         session.SessionChanged += (_, _) => changes++;
         clipboard.Clearing = static () => throw new InvalidOperationException("clipboard");

         Action end = () => session.EndSession();

         _ = end.Should().Throw<InvalidOperationException>().WithMessage("clipboard");
         _ = session.Database.Should().BeNull();
         _ = database.User.Should().BeNull();
         _ = changes.Should().Be(1);

         clipboard.Clearing = null;
      }

      [TestMethod]
      public async Task DeleteVaultAsync_DeletesSourceInsteadOfWritingBack()
      {
         using SessionService session = new();
         List<VaultWriteBackEventArgs> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e);

         FakeVaultSource source = new(VaultWriteBackResult.Written);
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = session.DeleteVaultAsync(database);
         _ = (await session.FlushWriteBacksAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();

         _ = source.WriteCount.Should().Be(0);
         _ = source.DeleteCount.Should().Be(1);
         _ = source.Disposed.Should().BeTrue();
         _ = reports.Should().BeEmpty();
      }

      [TestMethod]
      public async Task DeleteVaultAsync_RefusedBySource_IsReported()
      {
         using SessionService session = new();
         List<VaultWriteBackEventArgs> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e);

         FakeVaultSource source = new(VaultWriteBackResult.Written) { DeleteResult = false };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = session.DeleteVaultAsync(database);
         _ = (await session.FlushWriteBacksAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();

         _ = reports.Should().ContainSingle().Which.Message.Should().Be(Strings.Login_VaultDeleteRefused);
      }

      [TestMethod]
      public async Task FlushToSource_WritesBackWhileSessionStaysOpen()
      {
         using SessionService session = new();
         _ = (await session.FlushToSourceAsync()).Should().BeNull();

         FakeVaultSource source = new(VaultWriteBackResult.Written);
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = (await session.FlushToSourceAsync()).Should().Be(VaultWriteBackResult.Written);
         _ = source.WriteCount.Should().Be(1);
         _ = source.Disposed.Should().BeFalse();
         _ = session.Database.Should().BeSameAs(database);

         session.EndSession();
         _ = (await session.FlushWriteBacksAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();
         _ = source.WriteCount.Should().Be(2);
         _ = source.Disposed.Should().BeTrue();
      }

      [TestMethod]
      public async Task WriteBack_SourceDamaged_ReportsDedicatedMessage()
      {
         using SessionService session = new();
         List<VaultWriteBackEventArgs> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e);

         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, new FakeVaultSource(VaultWriteBackResult.SourceDamaged) { ConflictLabel = CONFLICT_LABEL });
         database.Close();
         _ = (await session.FlushWriteBacksAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();

         _ = reports.Should().ContainSingle().Which.Message.Should().Be(Strings.Format(nameof(Strings.Login_WriteBackSourceDamaged), CONFLICT_LABEL));
      }

      [TestMethod]
      public async Task DeleteVaultAsync_CompletesWithSourceResult()
      {
         using SessionService session = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written) { DeleteResult = false };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = (await session.DeleteVaultAsync(database)).Should().Be(VaultDeleteResult.ChangedElsewhere);
         _ = session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * The vault to delete is named by who confirmed it: once another one is open, or none,
       * nothing is deleted and the session goes on.
       */
      public async Task DeleteVaultAsync_OfAnotherVault_ChangesNothing()
      {
         UnitTestsHelper.ClearTestEnvironment();
         using SessionService session = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written);
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         IDatabase confirmed = UnitTestsHelper.CreateTestDatabase();

         _ = (await session.DeleteVaultAsync(confirmed)).Should().Be(VaultDeleteResult.SessionEnded);

         _ = session.Database.Should().BeSameAs(database);
         _ = database.User.Should().NotBeNull();
         _ = confirmed.User.Should().NotBeNull();
         _ = source.DeleteCount.Should().Be(0);
         _ = File.Exists(database.DatabaseFile).Should().BeTrue();
         _ = File.Exists(confirmed.DatabaseFile).Should().BeTrue();

         session.EndSession();
         _ = (await session.DeleteVaultAsync(confirmed)).Should().Be(VaultDeleteResult.SessionEnded, "no vault is open");
         _ = File.Exists(confirmed.DatabaseFile).Should().BeTrue();
         confirmed.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The username changed: the vault gets its new name once the session has written it
       * back, whoever ends that session. An auto-logout may not even wait for the save to
       * return.
       */
      [DataRow("the user, later")]
      [DataRow("an auto-logout, later")]
      [DataRow("an auto-logout, as soon as the vault is saved")]
      public async Task SaveThenRenameAtEnd_RenamesAfterTheLastWrite_WhoeverEndsTheSession(string end)
      {
         using SessionService session = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written) { RenameResult = true };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         VaultRename rename = new("renamed.pku");
         if (end.EndsWith("saved", StringComparison.Ordinal))
         {
            database.DatabaseSaved += (_, _) => database.Close();
         }

         await session.SaveThenRenameAtEndAsync(database, rename);
         if (end.StartsWith("an auto-logout", StringComparison.Ordinal))
         {
            database.Close();
            session.EndSession(closeDatabase: false);
         }
         else
         {
            _ = rename.Outcome.IsCompleted.Should().BeFalse("the session is still open");
            session.EndSession();
         }

         VaultRenameOutcome outcome = await rename.Outcome.WaitAsync(_patience);

         _ = outcome.Should().Be(new VaultRenameOutcome(true, VaultWriteBackResult.Written, "renamed.pku"));
         _ = source.WriteCount.Should().Be(1);
         _ = source.DisposedBeforeRename.Should().BeFalse();
         _ = source.Disposed.Should().BeTrue();
         _ = session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * The last changes went to a conflict copy, or could not be written: the vault keeps
       * the name under which the user knows it.
       */
      [DataRow(true)]
      [DataRow(false)]
      public async Task SaveThenRenameAtEnd_WriteBackNotDone_KeepsTheName(bool isConflict)
      {
         using SessionService session = new();
         FakeVaultSource source = isConflict
            ? new(VaultWriteBackResult.Conflict) { RenameResult = true }
            : new(new IOException(_secretPath)) { RenameResult = true };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         VaultRename rename = new("renamed.pku");

         await session.SaveThenRenameAtEndAsync(database, rename);
         session.EndSession();
         VaultRenameOutcome outcome = await rename.Outcome.WaitAsync(_patience);

         _ = outcome.Renamed.Should().BeFalse();
         _ = outcome.WriteBack.Should().Be(isConflict ? VaultWriteBackResult.Conflict : VaultWriteBackResult.Failed);
         _ = source.RenamedTo.Should().BeNull();
         _ = source.Disposed.Should().BeTrue();
      }

      [TestMethod]
      /*
       * The disk fails during the save: the vault still opens with the old username, and
       * keeps the name that goes with it. The settings stay open, and the session ends later.
       */
      public async Task SaveThenRenameAtEnd_FailedSave_KeepsTheName()
      {
         using SessionService session = new();
         HookSerializationCenter serialization = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written) { RenameResult = true };
         IDatabase database = _createDatabase(serialization);
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         VaultRename rename = new("renamed.pku");
         serialization.Serializing = static value =>
         {
            if (value is IUser)
            {
               throw new IOException("disk");
            }
         };

         Func<Task> saving = () => session.SaveThenRenameAtEndAsync(database, rename);
         _ = await saving.Should().ThrowAsync<IOException>();
         serialization.Serializing = null;
         session.EndSession();

         _ = (await rename.Outcome.WaitAsync(_patience)).Renamed.Should().BeFalse();
         _ = source.RenamedTo.Should().BeNull();
         _ = source.WriteCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * Nothing tells where the vault comes from: it is saved, and the answer does not wait
       * for the end of the session.
       */
      public async Task SaveThenRenameAtEnd_UntrackedVault_KeepsTheName()
      {
         using SessionService session = new();
         IDatabase database = _createDatabase();
         session.StartSession(database);
         VaultRename rename = new("renamed.pku");
         int saves = 0;
         database.DatabaseSaved += (_, _) => saves++;

         await session.SaveThenRenameAtEndAsync(database, rename);

         _ = (await rename.Outcome.WaitAsync(_patience)).Should()
            .Be(new VaultRenameOutcome(false, VaultWriteBackResult.Skipped, database.DatabaseFile));
         _ = saves.Should().Be(1);
      }

      [TestMethod]
      /*
       * An auto-logout is closing the vault when the user logs out: this second close may
       * return before the first one has told anybody. Whoever then waits for the last write,
       * to leave the app, does wait for it, and it is only written once.
       */
      public async Task EndSession_WhileTheVaultIsClosing_LeavesTheLastWriteToWaitFor()
      {
         using SessionService session = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written);
         IDatabase database = _createDatabase();
         using ManualResetEventSlim closed = new();
         using ManualResetEventSlim resume = new();

         // The first to be told: the session is only told once this returns.
         database.DatabaseClosed += (_, _) =>
         {
            closed.Set();
            _ = resume.Wait(_patience);
         };
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         Task autoLogout = Task.Run(database.Close);
         _ = closed.Wait(_patience).Should().BeTrue();

         session.EndSession();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = source.WriteCount.Should().Be(1);
         _ = source.Disposed.Should().BeTrue();

         resume.Set();
         await autoLogout;
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = source.WriteCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * A folder can take seconds to answer. The user saves, then logs out: the UI thread
       * does both without waiting, and the folder is written behind it.
       */
      public async Task Case01_QueuedOperation_LeavesTheCallersThread_EvenWhenTheQueueIsEmpty()
      {
         using FolderHost host = new();
         using ManualResetEventSlim folderAnswers = new();
         (IDatabase database, string[] passkeys) = await _startInFolderAsync(host);
         host.Folders.Gate = folderAnswers;
         Thread ui = new(() =>
         {
            host.Folders.UiThread = Thread.CurrentThread;
            _ = database.User!.AddService("New");
            database.Save();
            AppServices.Session.EndSession();
         });

         ui.Start();
         _ = ui.Join(_patience).Should().BeTrue();

         _ = AppServices.Session.Database.Should().BeNull();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromMilliseconds(50))).Should().BeFalse();
         _ = host.Folders.NamesIn().Should().BeEmpty();

         folderAnswers.Set();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = _servicesIn(host, passkeys).Should().Equal("New");
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * An operation that fails is the business of whoever asked for it: those who wait for
       * the queue, or for their turn in it, do not hear of it.
       */
      public async Task Case02_FaultedOperation_DoesNotReachWhoeverWaitsForTheQueue()
      {
         using SessionService session = new();
         TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
         Task<int> failing = session.RunSourceOperationAsync<int>(async () =>
         {
            await gate.Task;
            throw new IOException("checkout");
         });
         Task<bool> waiting = session.FlushWriteBacksAsync(_patience);
         Task<int> next = session.RunSourceOperationAsync(() => Task.FromResult(1));

         gate.SetResult();

         _ = (await waiting).Should().BeTrue();
         _ = (await next).Should().Be(1);
         Func<Task> asked = () => failing;
         _ = await asked.Should().ThrowAsync<IOException>();
      }

      [TestMethod]
      /*
       * The app goes to the background while the folder is busy, and the vault is locked
       * before the folder answers: the end of the session writes the last state. The write
       * asked for earlier has nothing left to do, nor to say.
       */
      public async Task Case03_FlushQueuedBeforeTheClose_SaysAndWritesNothingAfterIt()
      {
         using SessionService session = new();
         List<VaultWriteBackResult> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e.Result);
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         TaskCompletionSource busy = new(TaskCreationOptions.RunContinuationsAsynchronously);
         _ = session.RunSourceOperationAsync(async () =>
         {
            await busy.Task;
            return true;
         });

         Task<VaultWriteBackResult?> flush = session.FlushToSourceAsync();
         session.EndSession();
         busy.SetResult();

         _ = (await flush).Should().BeNull();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = source.WriteCount.Should().Be(1);
         _ = reports.Should().Equal(VaultWriteBackResult.Written);
      }

      [TestMethod]
      /*
       * Core cannot write the last edits to its file. Sending that file would tell the user
       * that they are safe: the failure is told instead.
       */
      public async Task Case04_FlushRefusedByCore_IsReportedAndWritesNoOlderState()
      {
         using SessionService session = new();
         List<VaultWriteBackEventArgs> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e);
         HookSerializationCenter serialization = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true };
         IDatabase database = _createDatabase(serialization);
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         _ = database.User!.AddService("New");
         serialization.Serializing = static _ => throw new IOException(_secretPath);

         _ = (await session.FlushToSourceAsync()).Should().Be(VaultWriteBackResult.Failed);

         _ = source.WriteCount.Should().Be(0);
         _ = reports.Should().ContainSingle().Which.Message.Should()
            .Be(Strings.Format(nameof(Strings.Login_LocalSaveFailed), Strings.Error_FileAccess), "the folder is not to blame");

         serialization.Serializing = null;
         session.EndSession();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = source.WriteCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * The folder is written at each save, not only at the end: the system may stop the app
       * without closing the vault.
       */
      public async Task Case05_Save_WritesTheFolderBeforeTheVaultCloses()
      {
         using FolderHost host = new();
         List<VaultWriteBackEventArgs> reports = [];
         AppServices.Session.WriteBackCompleted += (_, e) => reports.Add(e);
         (IDatabase database, string[] passkeys) = await _startInFolderAsync(host);

         _ = database.User!.AddService("New");
         database.Save();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         _ = AppServices.Session.Database.Should().BeSameAs(database);
         _ = _servicesIn(host, passkeys).Should().Equal("New");
         _ = reports.Should().ContainSingle().Which.Result.Should().Be(VaultWriteBackResult.Written);
         _ = reports[0].Message.Should().BeEmpty("the user is only told what they have to know");
         AppServices.Session.EndSession();
      }

      [TestMethod]
      /*
       * A vault opened by its path is the real file: Core has just written it.
       */
      public async Task Case06_PathVault_IsNotWrittenBackAfterASave()
      {
         using SessionService session = new();
         int reports = 0;
         session.WriteBackCompleted += (_, _) => reports++;
         FakeVaultSource source = new(VaultWriteBackResult.Written);
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         database.Save();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         _ = source.WriteCount.Should().Be(0);
         _ = reports.Should().Be(0);
      }

      [TestMethod]
      /*
       * Another device changed the vault while it was open here. The user is told once which
       * file holds their changes, and the next saves go there: the other version stays as
       * it is.
       */
      public async Task Case07_Conflict_IsToldOnce_AndTheSessionGoesOnInItsOwnFile()
      {
         using FolderHost host = new();
         (IDatabase database, string[] passkeys) = await _startInFolderAsync(host);
         database.Save();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         byte[] theirs = TestVault.Build("theirs");
         host.Folders.Put(FolderHost.Vault, theirs);
         List<VaultWriteBackEventArgs> reports = [];
         AppServices.Session.WriteBackCompleted += (_, e) => reports.Add(e);

         foreach (string service in (string[])["First", "Second"])
         {
            _ = database.User!.AddService(service);
            database.Save();
            _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         }

         _ = reports.Select(static report => report.Result).Should().Equal(VaultWriteBackResult.Conflict, VaultWriteBackResult.Written);
         _ = reports[0].Message.Should().Be(Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL));
         _ = reports[1].Message.Should().BeEmpty();
         _ = host.Folders.NamesIn().Should().Equal($"vault {CONFLICT_LABEL}", FolderHost.Vault);
         _ = host.Folders.Peek(FolderHost.Vault).Should().Equal(theirs);
         _ = _servicesIn(host, passkeys, $"vault {CONFLICT_LABEL}").Should().BeEquivalentTo("First", "Second");
         AppServices.Session.EndSession();
      }

      [TestMethod]
      /*
       * The vault to delete is not the one that was open: it stays, and the user is told
       * why. Same when the folder refuses, with another reason.
       */
      [DataRow(true)]
      [DataRow(false)]
      public async Task Case08_Delete_TellsAChangeElsewhereFromAFailure(bool isChanged)
      {
         using FolderHost host = new();
         (IDatabase database, _) = await _startInFolderAsync(host);
         database.Save();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         List<VaultWriteBackEventArgs> reports = [];
         AppServices.Session.WriteBackCompleted += (_, e) => reports.Add(e);
         if (isChanged)
         {
            host.Folders.Put(FolderHost.Vault, TestVault.Build("theirs"));
         }
         else
         {
            host.Folders.RefuseDelete = true;
         }

         VaultDeleteResult result = await AppServices.Session.DeleteVaultAsync(database);

         _ = result.Should().Be(isChanged ? VaultDeleteResult.ChangedElsewhere : VaultDeleteResult.Failed);
         _ = reports.Should().ContainSingle().Which.Message.Should().Be(isChanged ? Strings.Login_VaultDeleteRefused : Strings.Msg_VaultDeleteFailed);
         _ = host.Folders.NamesIn().Should().Equal(FolderHost.Vault);
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The user saves, then deletes the vault while the folder is still being written: once
       * the folder answers, that write ends, and the deletion follows. Nothing brings the
       * vault back.
       */
      public async Task Case09_FlushDuringADelete_DoesNotBringTheVaultBack()
      {
         using FolderHost host = new();
         using ManualResetEventSlim folderAnswers = new();
         (IDatabase database, _) = await _startInFolderAsync(host);
         host.Folders.Gate = folderAnswers;
         int calls = host.Folders.Calls.Count;

         database.Save();
         _ = SpinWait.SpinUntil(() => host.Folders.Calls.Count > calls, _patience).Should().BeTrue("the folder is being written");
         Task<VaultWriteBackResult?> flush = AppServices.Session.FlushToSourceAsync();
         Task<VaultDeleteResult> deletion = AppServices.Session.DeleteVaultAsync(database);
         folderAnswers.Set();

         _ = (await deletion.WaitAsync(_patience)).Should().Be(VaultDeleteResult.Deleted);
         _ = (await flush).Should().BeNull();
         _ = host.Folders.NamesIn().Should().BeEmpty();
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The disk is not the only thing that makes a write fail: the vault can close meanwhile,
       * be damaged or too big. Nobody waits for the write that follows a save, so each failure
       * is told, and the session still ends as it should.
       */
      public async Task Case10_WriteFailure_IsReported_WhateverItsCause()
      {
         using SessionService session = new();
         List<VaultWriteBackResult> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e.Result);
         Queue<Exception> failures = new(
         [
            new UnauthorizedAccessException(),
            new ObjectDisposedException(_secretPath),
            new NotSupportedException(),
            new InvalidDataException(),
            new CorruptedSourceException(_secretPath),
            new InsufficientMemoryException(),
            new IOException(),
         ]);
         int count = failures.Count;
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true, OnWrite = () => throw failures.Dequeue() };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         while (failures.Count > 1)
         {
            _ = (await session.FlushToSourceAsync()).Should().Be(VaultWriteBackResult.Failed);
         }

         session.EndSession();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         _ = reports.Should().HaveCount(count).And.OnlyContain(static result => result == VaultWriteBackResult.Failed);
         _ = source.Disposed.Should().BeTrue();
      }

      [TestMethod]
      /*
       * Before the folder is written, Core writes the last edits to its own file, and may wait
       * for a write already running: the thread that asks does neither.
       */
      public void Case11_Flush_WritesTheLastEditsOnAnotherThread()
      {
         using SessionService session = new();
         HookSerializationCenter serialization = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true };
         IDatabase database = _createDatabase(serialization);
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         ConcurrentQueue<Thread> writers = new();
         serialization.Serializing = _ => writers.Enqueue(Thread.CurrentThread);
         _ = database.User!.AddService("New");

         Thread ui = new(() => session.FlushToSourceAsync().GetAwaiter().GetResult());
         ui.Start();
         ui.Join();

         _ = writers.Should().NotBeEmpty().And.NotContain(ui);
         _ = source.WriteCount.Should().Be(1);
         serialization.Serializing = null;
      }

      [TestMethod]
      /*
       * The vault closes while the folder is being written, and that write fails. The write
       * that ends the session follows, with the last state: only that one is told.
       */
      public async Task Case12_FlushFailingAsTheVaultCloses_LeavesTheWordToTheLastWrite()
      {
         using SessionService session = new();
         List<VaultWriteBackResult> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e.Result);
         Queue<Action> writes = new(
         [
            () =>
            {
               session.EndSession();
               throw new IOException(_secretPath);
            },
            static () => { },
         ]);
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true, OnWrite = () => writes.Dequeue()() };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = (await session.FlushToSourceAsync()).Should().BeNull();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         _ = source.WriteCount.Should().Be(2);
         _ = reports.Should().Equal(VaultWriteBackResult.Written);
         _ = source.Disposed.Should().BeTrue();
      }

      [TestMethod]
      /*
       * Something nobody foresaw stops the last write, or the deletion: the vault can be
       * opened again, the user is told, and whoever waits for the new name or for the end of
       * the deletion gets an answer.
       */
      [DataRow(true)]
      [DataRow(false)]
      public async Task Case13_UnforeseenFailureAtTheEnd_StillEndsTheSession(bool isDeletion)
      {
         using SessionService session = new();
         List<VaultWriteBackEventArgs> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e);
         static void Fail() => throw new FormatException(_secretPath);
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true, OnWrite = Fail, OnDelete = Fail };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         if (isDeletion)
         {
            _ = (await session.DeleteVaultAsync(database).WaitAsync(_patience)).Should().Be(VaultDeleteResult.Failed);
         }
         else
         {
            VaultRename rename = new("renamed.pku");
            await session.SaveThenRenameAtEndAsync(database, rename);
            session.EndSession();
            VaultRenameOutcome outcome = await rename.Outcome.WaitAsync(_patience);
            _ = outcome.Renamed.Should().BeFalse();
            _ = outcome.WriteBack.Should().Be(VaultWriteBackResult.Failed);
         }

         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = source.Disposed.Should().BeTrue();
         _ = reports.Should().NotBeEmpty().And.OnlyContain(static report => report.Result == VaultWriteBackResult.Failed);
         _ = reports[^1].Message.Should().Be(isDeletion ? Strings.Msg_VaultDeleteFailed : Strings.Login_WriteBackFailed);
      }

      [TestMethod]
      /*
       * The vault was saved twice, then another program puts back the file of the first save,
       * or removes it. Nothing is new here when the session ends, but the folder no longer
       * has what the user was told was saved.
       */
      [DataRow(true)]
      [DataRow(false)]
      public async Task Case14_FolderThatLosesASavedVersion_GetsItBackAtTheEnd(bool isReplaced)
      {
         using FolderHost host = new();
         (IDatabase database, string[] passkeys) = await _startInFolderAsync(host);
         byte[] first = [];
         foreach (string service in (string[])["First", "Second"])
         {
            _ = database.User!.AddService(service);
            database.Save();
            _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
            first = service == "First" ? host.Folders.Peek(FolderHost.Vault)! : first;
         }

         if (isReplaced)
         {
            host.Folders.Put(FolderHost.Vault, first);
         }
         else
         {
            host.Folders.Remove(FolderHost.Vault);
         }

         List<VaultWriteBackEventArgs> reports = [];
         AppServices.Session.WriteBackCompleted += (_, e) => reports.Add(e);
         AppServices.Session.EndSession();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         string last = isReplaced ? $"vault {CONFLICT_LABEL}" : FolderHost.Vault;
         _ = _servicesIn(host, passkeys, last).Should().BeEquivalentTo("First", "Second");
         _ = reports.Should().ContainSingle().Which.Message.Should().Be(isReplaced
            ? Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL)
            : Strings.Login_WriteBackRestored);
         if (isReplaced)
         {
            _ = host.Folders.Peek(FolderHost.Vault).Should().Equal(first);
         }
      }

      [TestMethod]
      /*
       * The app leaves the screen while Core deletes the vault. Nothing is left to send, and
       * a failure would only worry the user.
       */
      public async Task Case15_FlushWhileCoreDeletes_SendsNothing()
      {
         using SessionService session = new();
         List<VaultWriteBackResult> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e.Result);
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true };
         IDatabase database = _createDatabase();
         Task<VaultWriteBackResult?>? flush = null;
         // Before the session hears of it, since it subscribes later.
         database.DatabaseClosed += (_, _) =>
         {
            flush = session.FlushToSourceAsync();
            _ = flush.Wait(_patience);
         };
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = (await session.DeleteVaultAsync(database)).Should().Be(VaultDeleteResult.Deleted);

         _ = (await flush!).Should().BeNull();
         _ = source.WriteCount.Should().Be(0);
         _ = source.DeleteCount.Should().Be(1);
         _ = reports.Should().Equal(VaultWriteBackResult.Skipped);
      }

      [TestMethod]
      /*
       * The username changed, but the vault cannot get its new name once the session has
       * written it. Someone may have replaced it since, and the private copy goes next: one
       * more write keeps both versions. Nothing is forgotten of what the last one had to
       * tell, and it was done even if the folder does not answer any more.
       */
      [DataRow("replaced", nameof(VaultWriteBackResult.Conflict))]
      [DataRow("removed, and the new name is taken", nameof(VaultWriteBackResult.Restored))]
      [DataRow("offline", nameof(VaultWriteBackResult.Written))]
      public async Task Case16_RefusedRename_WritesOnceMore(string cause, string expected)
      {
         using FolderHost host = new();
         (string[] passkeys, VaultRename rename) = await _saveForRenameAsync(host);
         byte[] other = TestVault.Build("other");
         if (cause.StartsWith("removed", StringComparison.Ordinal))
         {
            host.Folders.Put(rename.NewFileName, other);
            host.Folders.Remove(FolderHost.Vault);
         }
         else
         {
            _beforeTheRename(host, () =>
            {
               if (cause == "replaced")
               {
                  host.Folders.Put(FolderHost.Vault, other);
               }

               host.Folders.Offline = cause == "offline";
            });
         }

         (VaultRenameOutcome outcome, string message) = await _endAsync(rename);

         _ = outcome.Renamed.Should().BeFalse();
         _ = outcome.WriteBack.ToString().Should().Be(expected);
         _ = message.Should().Be(WriteBackText.Describe(outcome.WriteBack, CONFLICT_LABEL));
         _ = _servicesIn(host, passkeys, cause == "replaced" ? $"vault {CONFLICT_LABEL}" : FolderHost.Vault).Should().Equal("New");

         // Kept when the folder does not answer, and compared with it later.
         _ = host.PrivateCopies.Should().HaveCount(cause == "offline" ? 1 : 0);
         host.Folders.Offline = false;
         _ = (await host.Vaults.GetUnsentAsync(send: true)).News.Should().BeEmpty();
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The vault is removed just before it gets its new name, and its folder is full. The
       * user is told that the changes are only on this device, and they go to the folder later.
       */
      public async Task Case17_RefusedRename_VaultThatCannotBePutBack_IsTold()
      {
         using FolderHost host = new();
         (string[] passkeys, VaultRename rename) = await _saveForRenameAsync(host);
         _beforeTheRename(host, () =>
         {
            host.Folders.Remove(FolderHost.Vault);
            host.Folders.CutCreateAt = 40;
         });

         (VaultRenameOutcome outcome, string message) = await _endAsync(rename);

         _ = outcome.Renamed.Should().BeFalse();
         _ = outcome.WriteBack.Should().Be(VaultWriteBackResult.Failed);
         _ = message.Should().Be(Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FolderUnreachable));
         _ = host.PrivateCopies.Should().ContainSingle();

         host.Folders.CutCreateAt = null;
         _ = (await host.Vaults.GetUnsentAsync(send: true)).News.Should().Equal(Strings.Login_WriteBackRestored);
         _ = _servicesIn(host, passkeys).Should().Equal("New");
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The session ends by itself while the user confirms the deletion of their vault. Core
       * is the first to know, then the session. Nothing is deleted, and the answer is not
       * that the vault changed elsewhere.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case18_Delete_OnceTheSessionIsOver_SaysSo(bool isKnown)
      {
         using SessionService session = new();
         List<VaultWriteBackStage> stages = [];
         session.WriteBackCompleted += (_, e) => stages.Add(e.Stage);
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         database.Close();
         if (isKnown)
         {
            session.EndSession();
         }

         _ = (await session.DeleteVaultAsync(database)).Should().Be(VaultDeleteResult.SessionEnded);

         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = source.DeleteCount.Should().Be(0);
         _ = source.WriteCount.Should().Be(1, "the end of the session writes the vault");
         _ = stages.Should().Equal(VaultWriteBackStage.Last);
         _ = File.Exists(database.DatabaseFile).Should().BeTrue();
      }

      [TestMethod]
      /*
       * A write that ends or is finished later can put somebody else's version aside. The
       * next write that succeeds tells it, once: a failure has its own message, and must not
       * use it up.
       */
      public async Task Case19_OtherVersionPutAside_IsToldByTheNextSuccess()
      {
         using SessionService session = new();
         List<string> messages = [];
         session.WriteBackCompleted += (_, e) => messages.Add(e.Message);
         bool isOffline = true;
         FakeVaultSource source = new(VaultWriteBackResult.Written)
         {
            IsWorkingCopy = true,
            OtherLabel = CONFLICT_LABEL,
            OnWrite = () => _ = isOffline ? throw new IOException() : false,
         };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = (await session.FlushToSourceAsync()).Should().Be(VaultWriteBackResult.Failed);
         isOffline = false;
         _ = (await session.FlushToSourceAsync()).Should().Be(VaultWriteBackResult.Written);
         _ = (await session.FlushToSourceAsync()).Should().Be(VaultWriteBackResult.Written);

         _ = messages.Should().Equal(
            Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FileAccess),
            Strings.Format(nameof(Strings.Login_OtherVersionKept), CONFLICT_LABEL),
            string.Empty);
         session.EndSession();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * Each write says when it happened: an open vault tells its own, the login tells the
       * last one and a deletion.
       */
      public async Task Case20_WriteBack_SaysItsStage(bool isDeleted)
      {
         using SessionService session = new();
         List<VaultWriteBackStage> stages = [];
         session.WriteBackCompleted += (_, e) => stages.Add(e.Stage);
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         database.Save();
         if (isDeleted)
         {
            _ = (await session.DeleteVaultAsync(database)).Should().Be(VaultDeleteResult.Deleted);
         }
         else
         {
            session.EndSession();
         }

         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = stages.Should().Equal(VaultWriteBackStage.Open, isDeleted ? VaultWriteBackStage.Deletion : VaultWriteBackStage.Last);
      }

      [TestMethod]
      [DataRow(false, false)]
      [DataRow(true, false)]
      [DataRow(false, true)]
      [DataRow(true, true)]
      /*
       * A refused deletion says where the version that was open is now, when it became a
       * conflict copy, and tells somebody else's version put aside meanwhile.
       */
      public async Task Case21_RefusedDelete_TellsTheConflictCopies(bool isOursAside, bool isOtherAside)
      {
         const string OTHER_LABEL = "(conflict 2026-12-23 12-00-01).pku";
         using SessionService session = new();
         List<string> messages = [];
         session.WriteBackCompleted += (_, e) => messages.Add(e.Message);
         FakeVaultSource source = new(VaultWriteBackResult.Written)
         {
            IsWorkingCopy = true,
            DeleteResult = false,
            ConflictLabel = isOursAside ? CONFLICT_LABEL : null,
            OtherLabel = isOtherAside ? OTHER_LABEL : null,
         };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = (await session.DeleteVaultAsync(database)).Should().Be(VaultDeleteResult.ChangedElsewhere);

         _ = messages.Should().Equal(WriteBackText.Join(
            Strings.Login_VaultDeleteRefused,
            isOursAside ? Strings.Format(nameof(Strings.Login_OpenVersionKept), CONFLICT_LABEL) : string.Empty,
            isOtherAside ? Strings.Format(nameof(Strings.Login_OtherVersionKept), OTHER_LABEL) : string.Empty));
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The last write of a session fails: the session ends all the same without a failure of
       * its own, which would end an Android app, and the event of the vault tells it. What is
       * left in the file then goes to the folder.
       */
      public async Task Case22_LastWriteThatFails_EndsTheSession_AndIsLogged(bool isFull)
      {
         using SessionService session = new();
         RecordingLog log = new();
         AppServices.Log = log;
         HookSerializationCenter serialization = new();
         FakeVaultSource source = new(VaultWriteBackResult.Written) { IsWorkingCopy = true };
         IDatabase database = _createDatabase(serialization);
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         Exception failure = isFull ? new VaultFullException(_secretPath) : new IOException(_secretPath);
         serialization.Serializing = _ => throw failure;
         Exception? told = null;
         database.DatabaseClosed += (_, e) => told = e.Failure;

         session.EndSession();

         _ = told.Should().BeSameAs(failure);
         _ = session.Database.Should().BeNull();
         _ = log.Messages.Should().ContainSingle(static message => message.StartsWith("ERROR", StringComparison.Ordinal))
            .Which.Should().NotContain("secret");
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         _ = source.WriteCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * A host with paths deletes its vault before it answers, also on a UI thread, where an
       * await never goes on inline: it tells the user before its windows change.
       */
      public async Task Case23_Delete_OnAHostWithPaths_IsOverAtOnce()
      {
         using SessionService session = new();
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, new FakeVaultSource(VaultWriteBackResult.Skipped));
         session.StartSession(database);
         SynchronizationContext? context = SynchronizationContext.Current;
         Task<VaultDeleteResult> deletion;
         try
         {
            SynchronizationContext.SetSynchronizationContext(new UiContext());
            deletion = session.DeleteVaultAsync(database);
         }
         finally
         {
            SynchronizationContext.SetSynchronizationContext(context);
         }

         _ = deletion.IsCompleted.Should().BeTrue();
         _ = (await deletion).Should().Be(VaultDeleteResult.Deleted);
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The source fails once Core did its part of the deletion. At a path, that part was the
       * vault itself: only a leftover of an interrupted save stays. In a folder, it was the
       * private copy: the vault is still there.
       */
      public async Task Case24_DeleteThatFailsAfterCore_TellsWhatStays(bool isWorkingCopy)
      {
         using SessionService session = new();
         List<VaultWriteBackEventArgs> reports = [];
         session.WriteBackCompleted += (_, e) => reports.Add(e);
         FakeVaultSource source = new(VaultWriteBackResult.Written)
         {
            IsWorkingCopy = isWorkingCopy,
            OnDelete = static () => throw new IOException(_secretPath),
         };
         IDatabase database = _createDatabase();
         session.TrackVaultSource(database, source);
         session.StartSession(database);

         _ = (await session.DeleteVaultAsync(database)).Should().Be(isWorkingCopy ? VaultDeleteResult.Failed : VaultDeleteResult.LeftoverKept);

         VaultWriteBackEventArgs report = reports.Should().ContainSingle().Subject;
         _ = report.Stage.Should().Be(VaultWriteBackStage.Deletion);
         _ = report.Result.Should().Be(VaultWriteBackResult.Failed);
         _ = report.Message.Should().Be(isWorkingCopy ? Strings.Msg_VaultDeleteFailed : Strings.Msg_VaultLeftoverKept);
         _ = File.Exists(database.DatabaseFile).Should().BeFalse();
      }

      [TestMethod]
      /*
       * Whoever shows an open vault after its last write failed can still learn it, in the
       * language of the moment: the folder that refused, or this device. A write that
       * succeeds clears it, and so does the end of the session.
       */
      public async Task Case25_SourceProblem_IsThatOfTheLastWrite()
      {
         using SessionService session = new();
         HookSerializationCenter serialization = new();
         bool isOffline = true;
         FakeVaultSource source = new(VaultWriteBackResult.Written)
         {
            IsWorkingCopy = true,
            OnWrite = () => _ = isOffline ? throw new IOException(_secretPath) : false,
         };
         IDatabase database = _createDatabase(serialization);
         session.TrackVaultSource(database, source);
         session.StartSession(database);
         _ = session.SourceProblem.Should().BeEmpty();

         _ = await session.FlushToSourceAsync();
         string told = Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FileAccess);
         _ = session.SourceProblem.Should().Be(told);
         _ = LocalizationService.Apply("fr");
         _ = session.SourceProblem.Should().NotBe(told)
            .And.Be(Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), Strings.Error_FileAccess));

         isOffline = false;
         _ = await session.FlushToSourceAsync();
         _ = session.SourceProblem.Should().BeEmpty();

         _ = database.User!.AddService("New");
         serialization.Serializing = static _ => throw new IOException(_secretPath);
         _ = (await session.FlushToSourceAsync()).Should().Be(VaultWriteBackResult.Failed);
         _ = session.SourceProblem.Should().Be(Strings.Format(nameof(Strings.Login_LocalSaveFailed), Strings.Error_FileAccess));

         serialization.Serializing = null;
         session.EndSession();
         _ = session.SourceProblem.Should().BeEmpty();
         _ = (await session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
      }

      /// <summary>A session that saved a new username: its vault gets another name once it ends.</summary>
      private static async Task<(string[] Passkeys, VaultRename Rename)> _saveForRenameAsync(FolderHost host)
      {
         (IDatabase database, string[] passkeys) = await _startInFolderAsync(host);
         _ = database.User!.AddService("New");
         VaultRename rename = new("renamed.pku");
         await AppServices.Session.SaveThenRenameAtEndAsync(database, rename);
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         return (passkeys, rename);
      }

      // The last write lists the files of the folder, then the rename does.
      private static void _beforeTheRename(FolderHost host, Action change)
         => host.Folders.Once("List", () => host.Folders.Once("List", change));

      /// <summary>Ends the session, and returns what became of the vault with the only message of the end.</summary>
      private static async Task<(VaultRenameOutcome Outcome, string Message)> _endAsync(VaultRename rename)
      {
         List<VaultWriteBackEventArgs> reports = [];
         AppServices.Session.WriteBackCompleted += (_, e) => reports.Add(e);
         AppServices.Session.EndSession();
         VaultRenameOutcome outcome = await rename.Outcome.WaitAsync(_patience);
         return (outcome, reports.Should().ContainSingle().Which.Message);
      }

      private static IDatabase _createDatabase(ISerializationCenter? serialization = null)
      {
         UnitTestsHelper.ClearTestEnvironment();
         return _create(
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetRandomStringArray(1),
            serialization ?? UnitTestsHelper.SerializationCenter);
      }

      /// <summary>A new vault for the folder of <paramref name="host"/>, open in <see cref="AppServices.Session"/>.</summary>
      private static async Task<(IDatabase Database, string[] Passkeys)> _startInFolderAsync(FolderHost host)
      {
         IVaultSource source = await host.CreateAsync();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         IDatabase database = _create(source.WorkingPath, passkeys, UnitTestsHelper.SerializationCenter);
         AppServices.Session.TrackVaultSource(database, source);
         AppServices.Session.StartSession(database);
         return (database, passkeys);
      }

      private static IDatabase _create(string file, string[] passkeys, ISerializationCenter serialization)
         => Database.Create(
            UnitTestsHelper.CryptographyCenter,
            serialization,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            file,
            nameof(SessionServiceTests),
            passkeys);

      /// <summary>What another device finds in a vault of the folder.</summary>
      private static string[] _servicesIn(FolderHost host, string[] passkeys, string fileName = FolderHost.Vault)
      {
         string file = UnitTestsHelper.ComputeDatabaseFilePath(nameof(SessionServiceTests));
         _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
         File.WriteAllBytes(file, host.Folders.Peek(fileName)!);
         IDatabase database = UnitTestsHelper.OpenTestDatabase(passkeys, out _, username: nameof(SessionServiceTests));
         string[] services = [.. database.User!.Services.Select(static service => service.ServiceName)];
         database.Close();
         UnitTestsHelper.ClearTestEnvironment(nameof(SessionServiceTests));
         return services;
      }

      private sealed class FakeVaultSource : IVaultSource
      {
         private readonly VaultWriteBackResult _result;
         private readonly Exception? _failure;

         public FakeVaultSource(VaultWriteBackResult result) => _result = result;

         public FakeVaultSource(Exception failure) => _failure = failure;

         public Task Gate { get; init; } = Task.CompletedTask;

         public Action? OnWrite { get; init; }

         public Action? OnDelete { get; init; }

         public int WriteCount { get; private set; }

         public bool Disposed { get; private set; }

         public string WorkingPath => _secretPath;

         public string DisplayName => "vault.pku";

         public string Location => RenameResult && RenamedTo is not null ? RenamedTo : _secretPath;

         public bool IsWorkingCopy { get; init; }

         public string? ConflictLabel { get; init; }

         /// <summary>Given once, by the next <see cref="TakeOtherLabel"/>.</summary>
         public string? OtherLabel { get; set; }

         public string? TakeOtherLabel()
         {
            string? label = OtherLabel;
            OtherLabel = null;
            return label;
         }

         public bool DeleteResult { get; init; } = true;

         public int DeleteCount { get; private set; }

         public Task<VaultCheckoutResult> CheckoutAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(VaultCheckoutResult.Fresh);

         public Task<bool> DeleteAsync(CancellationToken cancellationToken = default)
         {
            DeleteCount++;
            OnDelete?.Invoke();
            return Task.FromResult(DeleteResult);
         }

         public bool RenameResult { get; init; }

         public string? RenamedTo { get; private set; }

         public bool DisposedBeforeRename { get; private set; }

         public Task<bool> RenameAsync(string newFileName, CancellationToken cancellationToken = default)
         {
            DisposedBeforeRename = Disposed;
            RenamedTo = newFileName;
            return Task.FromResult(RenameResult);
         }

         public async Task<VaultWriteBackResult> WriteBackAsync(CancellationToken cancellationToken = default)
         {
            await Gate.ConfigureAwait(false);
            WriteCount++;
            OnWrite?.Invoke();
            return _failure is null ? _result : throw _failure;
         }

         public ValueTask DisposeAsync()
         {
            Disposed = true;
            return ValueTask.CompletedTask;
         }
      }

      /// <summary>What a UI thread has: no continuation of an await goes on inline there.</summary>
      private sealed class UiContext : SynchronizationContext;
   }
}
