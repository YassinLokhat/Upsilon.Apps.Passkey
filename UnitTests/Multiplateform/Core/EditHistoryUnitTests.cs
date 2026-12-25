using System.Reflection;
using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class EditHistoryUnitTests
   {
      [TestMethod]
      /*
       * Field edits coalesce into one undo entry; Undo restores the original
       * value; Redo restores the edited value.
       */
      public void Case01_FieldEdit_UndoRedoRoundTrip()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         string original = service.ServiceName;

         service.ServiceName = "Renamed1";
         service.ServiceName = "Renamed2";

         _ = database.EditHistory.CanUndo.Should().BeTrue();
         _ = database.EditHistory.CanRedo.Should().BeFalse();

         database.EditHistory.Undo();

         _ = service.ServiceName.Should().Be(original);
         _ = database.EditHistory.CanUndo.Should().BeTrue(); // AddService still undoable
         _ = database.EditHistory.CanRedo.Should().BeTrue();

         database.EditHistory.Redo();

         _ = service.ServiceName.Should().Be("Renamed2");
         _ = database.EditHistory.CanRedo.Should().BeFalse();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Typing then reverting to the original value cancels the pending undo
       * entry for that field (same coalesce outcome as AutoSave).
       */
      public void Case02_FullRevert_DropsUndoEntryForField()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         string original = service.ServiceName;

         // Consume the AddService undo entry.
         database.EditHistory.Clear();

         service.ServiceName = "Temp";
         _ = database.EditHistory.CanUndo.Should().BeTrue();

         service.ServiceName = original;
         _ = database.EditHistory.CanUndo.Should().BeFalse();
         _ = service.HasChanged(nameof(service.ServiceName)).Should().BeFalse();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Undo of AddService removes the service; Redo brings it back.
       */
      public void Case03_AddService_UndoRedo()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         string itemId = service.ItemId;

         database.EditHistory.Undo();

         _ = database.User.Services.Should().BeEmpty();
         _ = database.EditHistory.CanRedo.Should().BeTrue();

         database.EditHistory.Redo();

         _ = database.User.Services.Should().ContainSingle(x => x.ItemId == itemId);
         _ = database.User.Services.Single().ServiceName.Should().Be(service.ServiceName);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * After Undo, a new user edit clears the redo stack.
       */
      public void Case04_NewEdit_ClearsRedo()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         database.EditHistory.Clear();

         service.Notes = "A";
         database.EditHistory.Undo();
         _ = database.EditHistory.CanRedo.Should().BeTrue();

         service.Notes = "B";
         _ = database.EditHistory.CanRedo.Should().BeFalse();
         _ = service.Notes.Should().Be("B");

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Close clears undo/redo. Explicit Save keeps the stack (session still open).
       */
      public void Case05_SaveKeepsStack_CloseClears()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         database.EditHistory.Clear();

         service.Notes = "kept-after-save";
         database.Save();

         _ = database.EditHistory.CanUndo.Should().BeTrue();

         database.EditHistory.Undo();
         _ = service.Notes.Should().BeEmpty();

         database.Close();

         // Re-open a fresh session; history must not survive Close.
         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.EditHistory.CanUndo.Should().BeFalse();
         _ = reopened.EditHistory.CanRedo.Should().BeFalse();

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Username / Passkeys changes are not recorded on the undo stack.
       */
      public void Case06_Credentials_NotUndoable()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.EditHistory.Clear();

         string originalUsername = database.User!.Username;
         database.User.Username = originalUsername + "_renamed";

         _ = database.EditHistory.CanUndo.Should().BeFalse();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Undo of a validated password commit restores the previous password.
       */
      public void Case07_PasswordCommit_Undo()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         string initialPassword = UnitTestsHelper.GetRandomString();
         IAccount account = service.AddAccount("Acc", UnitTestsHelper.Ids("id0"), initialPassword);
         database.EditHistory.Clear();

         string nextPassword = UnitTestsHelper.GetRandomString();
         account.Password = nextPassword;
         _ = account.Password.Should().Be(nextPassword);
         _ = database.EditHistory.CanUndo.Should().BeTrue();

         database.EditHistory.Undo();
         _ = account.Password.Should().Be(initialPassword);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Auto-logout with a non-empty undo stack: clearing the history raises
       * HistoryChanged on the session timer thread. A subscriber that throws
       * there (WPF cross-thread access) must not abort the close: the user is
       * cleared and DatabaseClosed is raised with LoginTimeoutReached.
       */
      public void Case08_SessionTimeout_ThrowingHistorySubscriber_StillCloses()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         User user = (User)database.User!;
         database.User!.Settings.LogoutTimeout = 1;
         _ = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         _ = database.EditHistory.CanUndo.Should().BeTrue();

         bool closed = false;
         bool loginTimeoutReached = false;
         database.DatabaseClosed += (_, e) =>
         {
            closed = true;
            loginTimeoutReached = e.LoginTimeoutReached;
         };
         database.EditHistory.HistoryChanged += (_, _) => throw new InvalidOperationException("Cross-thread access");

         typeof(User)
            .GetField("_sessionDeadlineUtc", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(user, DateTime.UtcNow.AddSeconds(-1));
         MethodInfo tick = typeof(User).GetMethod("_timer_Elapsed", BindingFlags.Instance | BindingFlags.NonPublic)!;

         Action act = () => tick.Invoke(user, [null, null]);

         _ = act.Should().Throw<TargetInvocationException>()
            .WithInnerException<InvalidOperationException>();
         _ = closed.Should().BeTrue();
         _ = loginTimeoutReached.Should().BeTrue();
         _ = database.User.Should().BeNull();
         _ = database.SessionLeftTime.Should().BeNull();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An account brought back by Redo keeps the date of its password, which
       * the update reminder reads. So does the one a login rebuilds from the
       * unsaved changes.
       */
      public void Case09_AddAccount_UndoRedo_KeepsTheDatedPassword()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service_" + UnitTestsHelper.GetUsername());
         database.Save();
         database.EditHistory.Clear();

         string password = UnitTestsHelper.GetRandomString();
         _ = service.AddAccount("Acc", UnitTestsHelper.Ids("id0"), password);

         while (database.EditHistory.CanUndo)
         {
            database.EditHistory.Undo();
         }

         _ = service.Accounts.Should().BeEmpty();

         // The first step alone brings the whole account back.
         database.EditHistory.Redo();
         _ = service.Accounts.Should().ContainSingle()
            .Which.Passwords.Values.Should().Equal(password);

         while (database.EditHistory.CanRedo)
         {
            database.EditHistory.Redo();
         }

         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         IAccount merged = reopened.User!.Services.Single().Accounts.Single();
         _ = merged.Password.Should().Be(password);
         _ = merged.Passwords.Values.Should().Equal(password);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The accounts are moved, one is added, they are moved again. Each undo
       * gives back the accounts, and their order, as they were just before the
       * edit it reverts; each redo goes the other way.
       */
      public void Case10_UndoAfterTwoMoves_KeepsTheAccountAddedInBetween()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         IService service = database.User!.AddService("Service");
         _ = service.AddAccount("a", UnitTestsHelper.Ids("a@test"), "password a");
         _ = service.AddAccount("b", UnitTestsHelper.Ids("b@test"), "password b");
         database.Save();
         database.EditHistory.Clear();

         _moveAccounts(database);
         _ = _service(database).AddAccount("c", UnitTestsHelper.Ids("c@test"), "password c");
         _moveAccounts(database);
         _ = _accountLabels(database).Should().Be("cab");

         foreach (string labels in new[] { "bac", "ba", "ab" })
         {
            database.EditHistory.Undo();
            _ = _accountLabels(database).Should().Be(labels);
         }

         _ = database.EditHistory.CanUndo.Should().BeFalse();

         foreach (string labels in new[] { "ba", "bac", "cab" })
         {
            database.EditHistory.Redo();
            _ = _accountLabels(database).Should().Be(labels);
         }

         _ = database.EditHistory.CanRedo.Should().BeFalse();
         _ = _service(database).Accounts.First().Password.Should().Be("password c");

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A field is edited, then another one, then the first one again. Each undo
       * gives back the value its edit replaced, not the last saved one.
       */
      public void Case11_Undo_GivesBackTheValueTheEditReplaced()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         IService service = database.User!.AddService("A");
         database.Save();
         database.EditHistory.Clear();

         service.ServiceName = "B";
         service.Notes = "notes";
         service.ServiceName = "C";

         foreach ((string name, string notes) in new[] { ("B", "notes"), ("B", string.Empty), ("A", string.Empty) })
         {
            _ = database.User.HasChanged().Should().BeTrue();
            database.EditHistory.Undo();
            _ = service.ServiceName.Should().Be(name);
            _ = service.Notes.Should().Be(notes);
         }

         _ = database.EditHistory.CanUndo.Should().BeFalse();
         _ = database.User.HasChanged().Should().BeFalse();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * What is typed in one field is one step, until a save, an undo or a redo:
       * undoing what was typed since brings back the value it left.
       */
      public void Case12_Typing_IsOneStepUntilASaveAnUndoOrARedo()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         IService service = database.User!.AddService("A");
         database.Save();
         database.EditHistory.Clear();

         service.ServiceName = "Ab";
         service.ServiceName = "Abc";
         database.Save();
         service.ServiceName = "Abcd";
         service.ServiceName = "Abcde";

         database.EditHistory.Undo();
         _ = service.ServiceName.Should().Be("Abc");
         _ = database.User.HasChanged().Should().BeFalse();

         database.EditHistory.Undo();
         _ = service.ServiceName.Should().Be("A");
         _ = database.User.HasChanged().Should().BeTrue();
         _ = database.EditHistory.CanUndo.Should().BeFalse();

         database.EditHistory.Redo();
         service.ServiceName = "Abcx";
         database.EditHistory.Undo();
         _ = service.ServiceName.Should().Be("Abc");

         service.ServiceName = "Abcy";
         database.EditHistory.Undo();
         _ = service.ServiceName.Should().Be("Abc");

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An account added with its password, or imported with its old ones, is one
       * step: one undo removes it, one redo brings it back with its passwords.
       */
      public void Case13_NewAccount_IsOneStep()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         Service service = (Service)database.User!.AddService("Service");
         database.Save();
         database.EditHistory.Clear();

         Dictionary<DateTime, IProtectedSecret> importedPasswords = new()
         {
            [DateTime.Now.AddYears(-2)] = UnitTestsHelper.SecretMemoryProtector.Protect("old"),
            [DateTime.Now.AddYears(-1)] = UnitTestsHelper.SecretMemoryProtector.Protect("new"),
         };

         foreach ((Action add, string[] passwords) in new (Action, string[])[]
         {
            (() => _ = ((IService)service).AddAccount("Added", UnitTestsHelper.Ids("added@test"), "new"), ["new"]),
            (() => _ = service.AddAccount("Imported", UnitTestsHelper.Ids("imported@test"), "new", importedPasswords), ["old", "new"]),
         })
         {
            add();

            database.EditHistory.Undo();
            _ = _service(database).Accounts.Should().BeEmpty();
            _ = database.EditHistory.CanUndo.Should().BeFalse();

            database.EditHistory.Redo();
            IAccount account = _service(database).Accounts.Single();
            _ = account.Password.Should().Be("new");
            _ = account.Passwords.OrderBy(x => x.Key).Select(x => x.Value).Should().Equal(passwords);
            _ = database.EditHistory.CanRedo.Should().BeFalse();

            database.EditHistory.Undo();
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Each validated password is a step of its own. The one an undo gives back
       * is also the one the next login recovers, in an account not saved yet too.
       */
      public void Case14_UndonePassword_IsNotTheOneRecovered()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IAccount account = database.User!.AddService("Service").AddAccount("Account", UnitTestsHelper.Ids("id@test"));

         account.Password = "first";
         account.Password = "second";
         database.EditHistory.Undo();
         _ = account.Password.Should().Be("first");
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         IAccount recovered = _service(reopened).Accounts.Single();
         _ = recovered.Password.Should().Be("first");
         _ = recovered.Passwords.Values.Should().Equal("first");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The vault closes on another thread while an undo records its activity:
       * the undo fails as any edit of a closed vault, and leaves no step.
       */
      public void Case15_UndoWhileTheVaultCloses_LeavesNoStep()
      {
         UnitTestsHelper.ClearTestEnvironment();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = Database.Create(cryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            UnitTestsHelper.GetRandomStringArray());
         _ = database.User!.AddService("Service");

         bool closed = false;
         cryptographyCenter.EncryptingAsymmetrically = () =>
         {
            // Once: the close records activities too.
            cryptographyCenter.EncryptingAsymmetrically = null;
            closed = Task.Run(database.Close).Wait(TimeSpan.FromSeconds(60));
         };

         _ = database.EditHistory.Invoking(x => x.Undo()).Should().Throw<ObjectDisposedException>();
         _ = closed.Should().BeTrue();
         _ = database.EditHistory.CanUndo.Should().BeFalse();
         _ = database.EditHistory.CanRedo.Should().BeFalse();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An account or a service that an undo brings back takes its place again,
       * whether it was the first, the last or another one. The last deletion comes
       * back first; a redo takes each of them out again.
       */
      public void Case16_UndoneDeletion_GivesTheItemItsPlaceBack()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         IUser user = database.User!;

         foreach (string name in new[] { "A", "B", "C", "D" })
         {
            _ = user.AddService(name);
         }

         IService edited = user.Services.First();
         foreach (string label in new[] { "a", "b", "c", "d" })
         {
            _ = edited.AddAccount(label, UnitTestsHelper.Ids(label));
         }

         database.Save();

         foreach (string label in new[] { "b", "a", "d" })
         {
            IService service = user.Services.First();
            service.DeleteAccount(service.Accounts.Single(x => x.Label == label));
         }

         foreach (string name in new[] { "C", "D", "A" })
         {
            user.DeleteService(user.Services.Single(x => x.ServiceName == name));
         }

         string[] steps = ["ABCD abcd", "ABCD acd", "ABCD cd", "ABCD c", "ABD c", "AB c", "B "];
         _ = _vault(user).Should().Be(steps[^1]);

         foreach (string step in steps.Reverse().Skip(1))
         {
            database.EditHistory.Undo();
            _ = _vault(user).Should().Be(step);
         }

         foreach (string step in steps.Skip(1))
         {
            database.EditHistory.Redo();
            _ = _vault(user).Should().Be(step);
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      // The services' names in their order, then the labels of the accounts of "A".
      private static string _vault(IUser user)
         => $"{string.Concat(user.Services.Select(x => x.ServiceName))} {string.Concat(user.Services.Where(x => x.ServiceName == "A").SelectMany(x => x.Accounts).Select(x => x.Label))}";

      // An undo or a redo can replace the service: look it up each time.
      private static IService _service(IDatabase database) => database.User!.Services.Single();

      private static string _accountLabels(IDatabase database)
         => string.Concat(_service(database).Accounts.Select(x => x.Label));

      private static void _moveAccounts(IDatabase database)
         => _service(database).Accounts = [.. _service(database).Accounts.Reverse()];
   }
}
