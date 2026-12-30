using FluentAssertions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   /// <summary>
   /// An edit, a save, a close and a deletion can each run on a thread of its own:
   /// none of them may meet another halfway.
   /// </summary>
   [TestClass]
   public sealed class SaveUnitTests
   {
      // Only reached by a test that fails: long enough for a loaded machine.
      private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);

      // Long enough for an action nothing holds back to end.
      private static readonly TimeSpan _shortWait = TimeSpan.FromMilliseconds(200);

      [TestMethod]
      /*
       * A save that runs while an edit records its activity writes the new value.
       * With the old one, the edit would be lost: the save also drops the pending
       * changes. Checked for every value of the vault, undo and redo included. The
       * username and the passkeys have their own rules, checked in UserUnitTests.
      */
      public void Case01_SaveInTheMiddleOfAnEdit_WritesTheEdit()
      {
         UnitTestsHelper.ClearTestEnvironment();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray(), cryptographyCenter);
         Database core = (Database)database;
         IUser user = database.User!;
         ISettings settings = user.Settings;
         IService service = user.AddService("Service");
         _ = user.AddService("Other service");
         IAccount account = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "password");
         _ = service.AddAccount("Other account", UnitTestsHelper.Ids("other@test"), "other password");
         database.Save();

         (string Name, Action Edit)[] edits =
         [
            ("account label", () => account.Label = "New label"),
            ("account identifiers", () => account.Identifiers = UnitTestsHelper.Ids("new@test", "second@test")),
            ("account password", () => account.Password = "new password"),
            ("account notes", () => account.Notes = "New notes"),
            ("account reminder", () => account.PasswordUpdateReminderDelay = 3),
            ("account options", () => account.Options = AccountOption.None),
            ("service name", () => service.ServiceName = "New name"),
            ("service address", () => service.Url = new Uri("https://new.test")),
            ("service notes", () => service.Notes = "New notes"),
            ("undo of the service notes", database.EditHistory.Undo),
            ("redo of the service notes", database.EditHistory.Redo),
            ("logout delay", () => settings.LogoutTimeout = 5),
            ("clipboard delay", () => settings.CleaningClipboardTimeout = 15),
            ("password display delay", () => settings.ShowPasswordDelay = 10),
            ("number of old passwords", () => settings.NumberOfOldPasswordToKeep = 1),
            ("months of activity", () => settings.NumberOfMonthActivitiesToKeep = 6),
            ("alerts to notify", () => settings.AlertsToNotify = new AlertKindList([AlertKinds.WeakPasskey])),
            ("language", () => settings.Language = "fr"),
            ("theme", () => settings.Theme = "dark"),
            ("accent color", () => settings.Accent = "pink"),
            ("new account", () => _ = service.AddAccount("New account", UnitTestsHelper.Ids("added@test"), "added password")),
            ("list of accounts", () => service.Accounts = [.. service.Accounts.Reverse()]),
            ("deletion of an account", () => service.DeleteAccount(account)),
            ("new service", () => _ = user.AddService("New service")),
            ("undo of the new service", database.EditHistory.Undo),
            ("redo of the new service", database.EditHistory.Redo),
            ("list of services", () => user.Services = [.. user.Services.Reverse()]),
            ("deletion of a service", () => user.DeleteService(service)),
         ];

         foreach ((string name, Action edit) in edits)
         {
            string before = _content(core.User!);
            _editAndSave(cryptographyCenter, database, edit);
            string content = _content(core.User!);
            _ = content.Should().NotBe(before, name);

            using User saved = core.FileLocker.Open<User>(core.DatabaseFileEntry, core.Passkeys);
            _ = _content(saved).Should().Be(content, name);
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Adding an account records two changes: the account, then its passwords. A
       * save in between leaves the second one pending: the next login finds the
       * account that change is about, so it opens the vault.
      */
      public void Case02_SaveWhileAnAccountIsAdded_LeavesAnAutoSaveTheNextLoginReads()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _createDatabase(passkeys, cryptographyCenter);
         IService service = database.User!.AddService("Service");
         database.Save();

         _editAndSave(cryptographyCenter, database, () => _ = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "password"));
         _ = database.User.HasChanged().Should().BeTrue();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         IAccount account = reopened.User!.Services.Single().Accounts.Single();
         _ = account.Label.Should().Be("Account");
         _ = account.Password.Should().Be("password");
         _ = account.Passwords.Values.Should().Equal("password");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An edit made while the vault is being written waits for the end of that
       * write, which never sees half of it. It stays pending: the next login finds
       * it.
      */
      public void Case03_EditWhileTheVaultIsWritten_StaysPending()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(passkeys, serializationCenter: serializationCenter);

         Task? edit = null;
         serializationCenter.Serializing = value =>
         {
            if (value is not User user
               || edit is not null)
            {
               return;
            }

            edit = Task.Run(() => database.User!.AddService("Pending"));
            _ = edit.Wait(_shortWait).Should().BeFalse();
            _ = user.Services.Should().BeEmpty();
         };

         database.Save();
         serializationCenter.Serializing = null;
         _ = edit!.Wait(_timeout).Should().BeTrue();
         _ = database.User!.HasChanged().Should().BeTrue();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault closed while a save stretches new passkeys waits for that save: the
       * vault opens with the new passkeys, and the closed session keeps none of the
       * keys.
      */
      public void Case04_Close_WaitsForASaveAlreadyStarted()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray(), cryptographyCenter);

         _saveNewPasskeysAndCall(cryptographyCenter, database, newPasskeys, database.Close);
         _ = ((Database)database).Passkeys.Should().BeEmpty();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Saved");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault deleted while a save runs is deleted once that save has ended, and
       * leaves nothing behind: no vault, no session lock, no temp file.
      */
      public void Case05_Delete_WaitsForASaveAlreadyStarted()
      {
         UnitTestsHelper.ClearTestEnvironment();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray(), cryptographyCenter);

         _saveNewPasskeysAndCall(cryptographyCenter, database, UnitTestsHelper.GetRandomStringArray(), database.Delete);

         _ = Directory.GetFiles(UnitTestsHelper.ComputeDatabaseFileDirectory()).Should().BeEmpty();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A save that comes while the vault closes waits for the end of the close,
       * then fails as on any closed vault. The file keeps what the close left in
       * it: the edit is still in the autosave.
      */
      public async Task Case06_SaveWhileTheVaultCloses_IsRefused()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(passkeys, serializationCenter: serializationCenter);
         _ = database.User!.AddService("Pending");
         database.FlushPendingChanges();

         // Nothing is left to write but the end of the session, in the log.
         Task? save = null;
         serializationCenter.Serializing = value =>
         {
            if (value is not ActivityCenter
               || save is not null)
            {
               return;
            }

            save = Task.Run(database.Save);
            _ = save.Wait(_shortWait).Should().BeFalse();
         };

         database.Close();
         serializationCenter.Serializing = null;
         _ = await FluentActions.Awaiting(() => save!.WaitAsync(_timeout)).Should().ThrowAsync<NullValueException>().ConfigureAwait(false);

         _ = UnitTestsHelper.ReadFileZipEntry(UnitTestsHelper.ComputeDatabaseFilePath(), "autosave").Should().NotBeEmpty();
         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Another program replaces the file once the vault is written, just before
       * the save writes the activity log again. What the save wrote is no longer in
       * the file: the save says so, unlike when the disk refuses that last write
       * (see FlushPendingChangesUnitTests).
      */
      public void Case07_Save_ReportsAFileReplacedBeforeItsLastWrite()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string file = UnitTestsHelper.ComputeDatabaseFilePath();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray(), serializationCenter: serializationCenter);

         bool vaultWritten = false;
         serializationCenter.Serializing = value =>
         {
            vaultWritten |= value is User;

            if (vaultWritten
               && value is ActivityCenter)
            {
               File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-5));
            }
         };

         _ = database.Invoking(x => x.Save()).Should().Throw<ExternalVaultReplacedException>();
         serializationCenter.Serializing = null;

         // The close writes to that file too.
         _ = database.Invoking(x => x.Close()).Should().Throw<ExternalVaultReplacedException>();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An edit that comes once the vault is closed is refused before it changes
       * anything: neither the vault, nor the pending changes.
      */
      public void Case08_EditOnAClosedVault_ChangesNothing()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         IUser user = database.User!;
         IService service = user.AddService("Service");
         IAccount account = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "password");
         database.Save();
         database.Close();

         _ = user.Invoking(x => x.AddService("New service")).Should().Throw<ObjectDisposedException>();
         _ = service.Invoking(x => x.ServiceName = "New name").Should().Throw<ObjectDisposedException>();
         _ = account.Invoking(x => x.Password = "new password").Should().Throw<ObjectDisposedException>();

         _ = user.Services.Should().ContainSingle().Which.ServiceName.Should().Be("Service");
         _ = account.Password.Should().Be("password");
         _ = account.Passwords.Values.Should().Equal("password");
         _ = user.HasChanged().Should().BeFalse();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The session times out while a save stretches new passkeys. The timer closes
       * the vault once that save has ended. A tick that comes meanwhile does not
       * wait, and does not record the timeout again.
      */
      public void Case09_SessionTimeoutDuringASave_ClosesOnceTheSaveEnds()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray(), cryptographyCenter);
         User user = ((Database)database).User!;
         database.User!.Settings.LogoutTimeout = 1;
         database.User.Passkeys = newPasskeys;

         using ManualResetEventSlim closed = new();
         bool loginTimeoutReached = false;
         database.DatabaseClosed += (_, e) =>
         {
            loginTimeoutReached = e.LoginTimeoutReached;
            closed.Set();
         };

         using ManualResetEventSlim recording = new();
         cryptographyCenter.SlowHashing = () =>
         {
            // Once: a save stretches the passkeys one by one.
            if (recording.IsSet)
            {
               return;
            }

            // The session timer, which ticks every second, records the timeout.
            cryptographyCenter.EncryptingAsymmetrically = recording.Set;
            typeof(User)
               .GetField("_sessionDeadlineUtc", BindingFlags.Instance | BindingFlags.NonPublic)!
               .SetValue(user, DateTime.UtcNow.AddSeconds(-1));
            _ = recording.Wait(_timeout).Should().BeTrue();
            cryptographyCenter.EncryptingAsymmetrically = null;
            _ = closed.Wait(_shortWait).Should().BeFalse();

            MethodInfo tick = typeof(User).GetMethod("_timer_Elapsed", BindingFlags.Instance | BindingFlags.NonPublic)!;
            _ = Task.Run(() => tick.Invoke(user, [null, null])).Wait(_timeout).Should().BeTrue();
         };

         database.Save();
         cryptographyCenter.SlowHashing = null;
         _ = closed.Wait(_timeout).Should().BeTrue();
         _ = loginTimeoutReached.Should().BeTrue();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User!.Settings.LogoutTimeout.Should().Be(1);
         _ = reopened.Activities!.Count(x => x.EventType == ActivityEventType.LoginSessionTimeoutReached).Should().Be(1);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The vault is closed while another thread is already closing it, as when the
       * user quits during an auto-logout: the second close returns only once the
       * first one has written everything. One made by the thread that is closing the
       * vault, or by a handler of DatabaseClosed, returns at once.
      */
      public void Case10_SecondClose_WaitsForTheFirst()
      {
         UnitTestsHelper.ClearTestEnvironment();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray(), serializationCenter: serializationCenter);
         int closedCount = 0;
         database.DatabaseClosed += (_, _) =>
         {
            closedCount++;
            database.Close();
         };
         database.FlushPendingChanges();

         // Nothing is left to write but the end of the session, in the log.
         Task? second = null;
         serializationCenter.Serializing = value =>
         {
            if (value is not ActivityCenter
               || second is not null)
            {
               return;
            }

            second = Task.Run(database.Close);
            _ = second.Wait(_shortWait).Should().BeFalse();
            database.Close();
         };

         _ = Task.Run(database.Close).Wait(_timeout).Should().BeTrue();
         _ = second!.Wait(_timeout).Should().BeTrue();
         _ = closedCount.Should().Be(1);
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The file is damaged once the vault is written, just before the save writes
       * the activity log again: the vault can no longer be read, and the save says
       * so.
      */
      public void Case11_Save_ReportsAFileDamagedBeforeItsLastWrite()
      {
         UnitTestsHelper.ClearTestEnvironment();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray(), serializationCenter: serializationCenter);
         FileLocker locker = ((Database)database).FileLocker;

         bool vaultWritten = false;
         serializationCenter.Serializing = value =>
         {
            vaultWritten |= value is User;

            if (vaultWritten
               && value is ActivityCenter)
            {
               // Through the session's own handle: Windows lets no other one write.
               FileStream file = (FileStream)typeof(FileLocker)
                  .GetField("_stream", BindingFlags.Instance | BindingFlags.NonPublic)!
                  .GetValue(locker)!;
               file.SetLength(file.Length / 2);
            }
         };

         _ = database.Invoking(x => x.Save()).Should().Throw<CorruptedSourceException>();
         serializationCenter.Serializing = null;

         // The close reads that file too.
         _ = database.Invoking(x => x.Close()).Should().Throw<CorruptedSourceException>();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The session times out while the user deletes the vault: the auto-logout comes
       * once the file is gone, and closes the vault before the deletion does. It has
       * no log to write any more: no write fails, and no file comes back.
      */
      public void Case12_SessionTimeoutDuringADeletion_WritesNothing()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string file = UnitTestsHelper.ComputeDatabaseFilePath();
         IDatabase database = _createDatabase(UnitTestsHelper.GetRandomStringArray());
         Database core = (Database)database;
         _ = database.User!.AddService("Pending");
         List<LogoutEventArgs> told = [];
         database.DatabaseClosed += (_, e) => told.Add(e);
         FieldInfo closing = typeof(Database).GetField("_closed", BindingFlags.Instance | BindingFlags.NonPublic)!;

         // The deletion waits for a tick of the session timer once the file is gone. It
         // has a thread of its own (LongRunning), as the auto-logout has: the ticks wait
         // for that same gate on the workers of the thread pool, one more each second, and
         // can take them all before the deletion gets one.
         Lock timerGate = (Lock)typeof(User)
            .GetField("_timerGate", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(core.User)!;
         Task delete;
         Task autoLogout;
         lock (timerGate)
         {
            delete = Task.Factory.StartNew(database.Delete, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _ = SpinWait.SpinUntil(() => delete.IsCompleted || !File.Exists(file), _timeout).Should().BeTrue();
            _ = delete.Exception.Should().BeNull();
            autoLogout = Task.Factory.StartNew(() => core.Close(logCloseEvent: true, loginTimeoutReached: true), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _ = SpinWait.SpinUntil(() => (int)closing.GetValue(core)! == 1, _timeout).Should().BeTrue();
         }

         _ = Task.WaitAll([delete, autoLogout], _timeout).Should().BeTrue();
         LogoutEventArgs end = told.Should().ContainSingle().Subject;
         _ = end.LoginTimeoutReached.Should().BeTrue();
         _ = end.Failure.Should().BeNull();
         _ = Directory.GetFiles(UnitTestsHelper.ComputeDatabaseFileDirectory()).Should().BeEmpty();
         UnitTestsHelper.ClearTestEnvironment();
      }

      /// <summary>
      /// Makes <paramref name="edit"/>, and saves the vault while it records its
      /// first activity.
      /// </summary>
      private static void _editAndSave(SealGuardCryptographyCenter cryptographyCenter, IDatabase database, Action edit)
      {
         bool saved = false;
         cryptographyCenter.EncryptingAsymmetrically = () =>
         {
            // The save records an activity too.
            if (!saved)
            {
               saved = true;
               database.Save();
            }
         };

         edit();
         cryptographyCenter.EncryptingAsymmetrically = null;
         _ = saved.Should().BeTrue();
      }

      /// <summary>
      /// Saves new passkeys, and starts <paramref name="action"/> on another thread
      /// while the save stretches them: it must wait for the end of the save, which
      /// ends normally.
      /// </summary>
      private static void _saveNewPasskeysAndCall(SealGuardCryptographyCenter cryptographyCenter, IDatabase database, string[] newPasskeys, Action action)
      {
         int saveCount = 0;
         database.DatabaseSaved += (_, _) => saveCount++;
         _ = database.User!.AddService("Saved");
         database.User.Passkeys = newPasskeys;

         Task? running = null;
         cryptographyCenter.SlowHashing = () =>
         {
            // Once: a save stretches the passkeys one by one.
            if (running is null)
            {
               running = Task.Run(action);
               _ = running.Wait(_shortWait).Should().BeFalse();
            }
         };

         database.Save();
         cryptographyCenter.SlowHashing = null;
         _ = running!.Wait(_timeout).Should().BeTrue();
         _ = saveCount.Should().Be(1);
      }

      /// <summary>What a vault holds, apart from its credentials, as it is stored.</summary>
      private static string _content(User user)
         => UnitTestsHelper.SerializationCenter.Serialize(new { user.Services, user.Settings });

      private static IDatabase _createDatabase(string[] passkeys,
         ICryptographyCenter? cryptographyCenter = null,
         ISerializationCenter? serializationCenter = null,
         [CallerMemberName] string username = "")
         => Database.Create(cryptographyCenter ?? UnitTestsHelper.CryptographyCenter,
            serializationCenter ?? UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(username),
            username,
            passkeys);
   }
}
