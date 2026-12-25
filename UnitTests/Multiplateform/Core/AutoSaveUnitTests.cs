using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   /// <summary>
   /// The unsaved changes give the next login the vault as it was left, and stay
   /// in the file no longer than needed.
   /// </summary>
   [TestClass]
   public sealed class AutoSaveUnitTests
   {
      [TestMethod]
      /*
       * Earlier versions numbered the changes with the clock. When it is set back
       * since then, the new changes still come after them: the account they add is
       * there once the replay reaches the changes made to it later.
       */
      public void Case01_ClockSetBack_KeepsTheOrderOfTheChanges()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Database core = (Database)database;
         IService service = database.User!.AddService("Service");
         database.Save();
         _ = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "password");

         // As an earlier version would have written them, ten years ahead.
         long ticks = DateTime.Now.AddYears(10).Ticks;
         foreach (Change change in core.AutoSave.Changes.Values.SelectMany(static x => x).OrderBy(static x => x.Index))
         {
            change.Index = ticks++;
         }

         ((IAutoSaveHost)core).SaveAutoSave(core.AutoSave);
         database.Close();

         IDatabase edited = _openMerged(passkeys);
         IAccount account = _account(edited);
         account.Label = "Renamed";
         account.Password = "new password";
         edited.Close();

         IDatabase reopened = _openMerged(passkeys);
         account = _account(reopened);
         _ = account.Label.Should().Be("Renamed");
         _ = account.Password.Should().Be("new password");
         _ = account.Passwords.OrderBy(static x => x.Key).Select(static x => x.Value).Should().Equal("password", "new password");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A password validated with a clock behind the date of the previous one is
       * still the latest one: the history keeps it, and the next login gives it
       * back.
       */
      public void Case02_ClockSetBack_KeepsTheNewPasswordTheLatest()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IAccount account = database.User!.AddService("Service").AddAccount("Account", UnitTestsHelper.Ids("id@test"), "first");
         Account core = (Account)account;
         core.Passwords = new() { [DateTime.Now.AddYears(1)] = core.Passwords.Values.Single() };
         database.User.Settings.NumberOfOldPasswordToKeep = 1;
         database.Save();

         account.Password = "second";
         _ = account.Passwords.Values.Should().Equal("second");
         database.Close();

         IDatabase reopened = _openMerged(passkeys);
         _ = _account(reopened).Password.Should().Be("second");
         _ = _account(reopened).Passwords.Values.Should().Equal("second");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A label is edited, the accounts are moved, then the label is put back. The
       * move is recorded with the accounts as they were at that time: the next
       * login gives the label its last value all the same.
       */
      public void Case03_FieldPutBackAfterAMove_IsRecoveredAsItWas()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("Service");
         IAccount account = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "password");
         _ = service.AddAccount("Other account", UnitTestsHelper.Ids("other@test"), "other password");
         database.Save();

         account.Label = "Temporary";
         service.Accounts = [.. service.Accounts.Reverse()];
         account.Label = "Account";
         _ = account.HasChanged().Should().BeFalse();
         _ = service.HasChanged().Should().BeTrue();
         database.Close();

         IDatabase reopened = _openMerged(passkeys);
         _ = reopened.User!.Services.Single().Accounts.Select(static x => x.Label).Should().Equal("Other account", "Account");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An edit is undone while another one is still to save: its value leaves the
       * file with the next write of the unsaved changes. Once nothing is left to
       * save, their entry goes too.
       */
      public void Case04_UndoneEdit_LeavesTheFile()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         Database core = (Database)database;
         IService service = database.User!.AddService("Service");
         IAccount account = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "password");
         database.Save();

         service.Notes = "kept";
         account.Password = "undone";
         database.FlushPendingChanges();
         _ = _storedValues(core).Should().Contain("kept").And.Contain("undone");

         database.EditHistory.Undo();
         database.FlushPendingChanges();
         _ = _storedValues(core).Should().Contain("kept").And.NotContain("undone");

         database.EditHistory.Undo();
         _ = database.User.HasChanged().Should().BeFalse();
         database.FlushPendingChanges();
         _ = core.FileLocker.Exists(core.AutoSaveFileEntry).Should().BeFalse();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A service is deleted, then an account of another one, and an undo brings
       * each of them back: the next login finds them at their place.
       */
      public void Case05_UndoneDeletion_IsRecoveredAtItsPlace()
         => _ = _recoverUndoneDeletions(static _ => { }).Should().Be("ABC abc");

      [TestMethod]
      /*
       * The unsaved changes give no place, as earlier versions write them, or one
       * out of the list: what the undo brought back is recovered all the same, at
       * an end of its list.
       */
      public void Case06_PlaceMissingOrOutOfTheList_IsRecoveredAtAnEnd()
      {
         _ = _recoverUndoneDeletions(static x => x.Position = null).Should().Be("ACB acb");
         _ = _recoverUndoneDeletions(static x => x.Position = int.MaxValue).Should().Be("ACB acb");
         _ = _recoverUndoneDeletions(static x => x.Position = -1).Should().Be("BAC bac");
      }

      /// <summary>
      /// Undoes the deletion of the second service, then of the second account of the
      /// last one, and gives the services and these accounts the next login finds,
      /// once <paramref name="rewrite"/> changed what the file holds.
      /// </summary>
      private static string _recoverUndoneDeletions(Action<Change> rewrite, [System.Runtime.CompilerServices.CallerMemberName] string username = "")
      {
         UnitTestsHelper.ClearTestEnvironment(username);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys, username);
         Database core = (Database)database;
         IUser user = database.User!;

         foreach (string name in new[] { "A", "B", "C" })
         {
            _ = user.AddService(name);
         }

         foreach (string label in new[] { "a", "b", "c" })
         {
            _ = user.Services.Last().AddAccount(label, UnitTestsHelper.Ids(label));
         }

         database.Save();
         user.DeleteService(user.Services.ElementAt(1));
         database.EditHistory.Undo();
         user.Services.Last().DeleteAccount(user.Services.Last().Accounts.ElementAt(1));
         database.EditHistory.Undo();

         foreach (Change change in core.AutoSave.Changes.Values.SelectMany(static x => x))
         {
            rewrite(change);
         }

         ((IAutoSaveHost)core).SaveAutoSave(core.AutoSave);
         database.Close();

         IDatabase reopened = _openMerged(passkeys, username);
         string recovered = string.Concat(reopened.User!.Services.Select(static x => x.ServiceName))
            + ' '
            + string.Concat(reopened.User.Services.Single(static x => x.ServiceName == "C").Accounts.Select(static x => x.Label));

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment(username);
         return recovered;
      }

      private static IDatabase _openMerged(string[] passkeys, [System.Runtime.CompilerServices.CallerMemberName] string username = "")
         => UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile, username);

      private static IAccount _account(IDatabase database)
         => database.User!.Services.Single().Accounts.Single();

      /// <summary>Every value the unsaved changes hold in the file.</summary>
      private static string _storedValues(Database core)
      {
         using AutoSave stored = core.FileLocker.Open<AutoSave>(core.AutoSaveFileEntry, core.Passkeys);
         return string.Join('\n', stored.Changes.Values.SelectMany(static x => x).Select(static x => $"{x.OldValue} {x.NewValue}"));
      }
   }
}
