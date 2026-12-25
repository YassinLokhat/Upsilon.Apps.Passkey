using FluentAssertions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   /// <summary>
   /// A login that fails, or that the close of the vault interrupts, leaves the
   /// unsaved changes and the activity log as they were in the file. Nobody is
   /// logged in before it succeeds.
   /// </summary>
   [TestClass]
   public sealed class LoginUnitTests
   {
      // Only reached by a test that fails: long enough for a loaded machine.
      private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);

      [TestMethod]
      /*
       * The vault closes on another thread while a login stretches its passkey,
       * reads the activity log or asks what to do with the unsaved changes: the
       * login fails, and leaves nothing in the closed vault. The next login still
       * finds the unsaved changes, and still reports a log that was tampered with:
       * the close did not seal a log that was not checked yet.
       */
      public void Case01_CloseDuringALogin_LeavesTheFileAsItWas()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);
         UnitTestsHelper.TamperActivityLogSignature(UnitTestsHelper.ComputeDatabaseFilePath());

         foreach (string step in new[] { "passkey", "activity log", "unsaved changes" })
         {
            SealGuardCryptographyCenter cryptographyCenter = new();
            IDatabase database = _openDatabase(cryptographyCenter);
            _ = database.Login(passkeys[0]).Should().BeNull();

            // Once: several threads read the log.
            int closeCount = 0;
            bool closed = false;
            void Close()
            {
               if (Interlocked.Increment(ref closeCount) == 1)
               {
                  closed = Task.Run(database.Close).Wait(_timeout);
               }
            }

            switch (step)
            {
               case "passkey":
                  cryptographyCenter.SlowHashing = Close;
                  break;
               case "activity log":
                  cryptographyCenter.DecryptingAsymmetrically = Close;
                  break;
               default:
                  database.AutoSaveDetected += (_, _) => Close();
                  break;
            }

            _ = database.Invoking(x => x.Login(passkeys[1])).Should().Throw<Exception>(step)
               .Where(ex => ex is ObjectDisposedException || ex is NullValueException);
            _ = closed.Should().BeTrue(step);

            Database core = (Database)database;
            _ = core.User.Should().BeNull(step);
            _ = core.Passkeys.Should().BeEmpty(step);
            _ = core.AutoSave.Changes.Should().BeEmpty(step);
            _ = core.ActivityCenter.Activities.Should().BeEmpty(step);
         }

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         _ = reopened.Activities!.Should().Contain(x => x.EventType == ActivityEventType.ActivityLogTampered);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The disk refuses to read the unsaved changes: the login fails, and leaves
       * nobody logged in. Nothing can be saved over these changes, one more passkey
       * unlocks nothing, and the close that follows leaves the vault as it was for
       * the next login.
       */
      public void Case02_FailedLogin_KeepsTheUnsavedChanges()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);

         HookSerializationCenter serializationCenter = new()
         {
            Deserializing = type =>
            {
               if (type == typeof(AutoSave))
               {
                  throw new IOException("simulated failure");
               }
            },
         };
         IDatabase database = _openDatabase(serializationCenter: serializationCenter);
         _ = database.Login(passkeys[0]).Should().BeNull();
         _ = database.Invoking(x => x.Login(passkeys[1])).Should().Throw<IOException>();
         _ = database.User.Should().BeNull();
         _ = database.Invoking(x => x.Save()).Should().Throw<NullValueException>();
         _ = database.Login(passkeys[1]).Should().BeNull();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The activity log cannot be read: the login fails, and stops the session
       * timer of the user it had just unlocked.
       */
      public void Case03_FailedLogin_StopsTheSessionTimer()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);

         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _openDatabase(cryptographyCenter);
         User? unlocked = null;
         cryptographyCenter.DecryptingAsymmetrically = () =>
         {
            unlocked = ((Database)database).User;
            throw new IOException("simulated failure");
         };

         _ = database.Login(passkeys[0]).Should().BeNull();
         _ = database.Invoking(x => x.Login(passkeys[1])).Should().Throw<AggregateException>();
         _ = database.User.Should().BeNull();
         _ = typeof(User)
            .GetField("_timerStopped", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(unlocked).Should().Be(true);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A host uses the vault while a login still reads the activity log: it finds
       * no user, and can neither save, import, export nor delete. The login then
       * finds the unsaved changes, and reports the log that was tampered with:
       * nothing sealed it before it was checked.
       */
      public void Case04_UseDuringALogin_FindsNobodyLoggedIn()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);
         UnitTestsHelper.TamperActivityLogSignature(UnitTestsHelper.ComputeDatabaseFilePath());

         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _openDatabase(cryptographyCenter);
         database.AutoSaveDetected += (_, e) => e.MergeBehavior = AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile;

         // Once: several threads read the log.
         int useCount = 0;
         cryptographyCenter.DecryptingAsymmetrically = () =>
         {
            if (Interlocked.Increment(ref useCount) != 1)
            {
               return;
            }

            _ = database.User.Should().BeNull();
            _ = database.SessionLeftTime.Should().BeNull();
            _ = database.Invoking(x => x.Save()).Should().Throw<NullValueException>();
            _ = database.Invoking(x => x.ImportFromFile("import.json")).Should().Throw<NullValueException>();
            _ = database.Invoking(x => x.ExportToFile("export.json")).Should().Throw<NullValueException>();
            _ = database.Invoking(x => x.Delete()).Should().Throw<NullValueException>();
         };

         _ = database.Login(passkeys[0]).Should().BeNull();
         IUser? user = database.Login(passkeys[1]);

         _ = useCount.Should().BePositive();
         _ = user.Should().NotBeNull();
         _ = database.User.Should().BeSameAs(user);
         _ = user!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         _ = database.Activities!.Should().Contain(x => x.EventType == ActivityEventType.ActivityLogTampered);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault at its size limit takes no more writes, and only its user can make
       * room in it: it still opens, and still logs its user in. The unsaved changes
       * are recovered, and stay unsaved until there is room. The activity log says
       * so.
       */
      public void Case05_FullVault_StillLogsItsUserIn()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);

         HookSerializationCenter serializationCenter = new() { Serializing = _refuseForSize };
         IDatabase database = _openDatabase(serializationCenter: serializationCenter);
         database.AutoSaveDetected += (_, e) => e.MergeBehavior = AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile;
         _ = database.Login(passkeys[0]).Should().BeNull();
         _ = database.Login(passkeys[1]).Should().NotBeNull();

         _ = database.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         _ = database.User.HasChanged().Should().BeTrue();
         _ = database.Activities!.Should().ContainSingle(x => x.EventType == ActivityEventType.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = database.Activities!.Should().NotContain(x => x.EventType == ActivityEventType.MergeAndSaveThenRemoveAutoSaveFile);
         _ = database.Invoking(x => x.Save()).Should().Throw<IOException>();

         serializationCenter.Serializing = null;
         database.Save();
         _ = database.User.HasChanged().Should().BeFalse();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         _ = reopened.Activities!.Count(x => x.EventType == ActivityEventType.DatabaseOpened).Should().Be(2);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault at its size limit holds unsaved changes that cannot be read: they
       * are discarded, which makes room, and the trace they leave is written then.
       */
      public void Case06_FullVault_StillDiscardsAnUnreadableAutoSave()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         UnitTestsHelper.WriteFileZipEntry(databaseFile, "autosave", "damaged");

         HookSerializationCenter serializationCenter = new() { Serializing = _refuseForSize };
         IDatabase database = _openDatabase(serializationCenter: serializationCenter);
         Database core = (Database)database;
         serializationCenter.Serializing = value =>
         {
            if (core.FileLocker.Exists(core.AutoSaveFileEntry))
            {
               _refuseForSize(value);
            }
         };
         _ = database.Login(passkeys[0]).Should().BeNull();
         _ = database.Login(passkeys[1]).Should().NotBeNull();

         _ = core.FileLocker.Exists(core.AutoSaveFileEntry).Should().BeFalse();
         using ActivityCenter stored = core.FileLocker.Open<ActivityCenter>(core.ActivityFileEntry);
         _ = stored.ActivityList.Should().Equal(core.ActivityCenter.ActivityList);
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.Activities!.Should().ContainSingle(x => x.EventType == ActivityEventType.AutoSaveDiscarded && x.NeedsReview);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault at its size limit closes without a failure when nobody is logged
       * in: nothing is lost but the trace of this visit.
       */
      public void Case07_FullVault_ClosesWithoutALogin()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);

         IDatabase database = _openDatabase(serializationCenter: new HookSerializationCenter { Serializing = _refuseForSize });
         _ = database.Login(passkeys[1]).Should().BeNull();
         _ = database.Invoking(x => x.Close()).Should().NotThrow();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * One more passkey is given to a vault already open, created or logged in: it
       * is refused, the session goes on, and its next save does not use that passkey.
       * The vault still opens with its own.
       */
      public void Case08_LoginOnAnOpenVault_IsRefusedAndChangesNoKey()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);

         IDatabase created = UnitTestsHelper.CreateTestDatabase(passkeys);
         _ = created.Invoking(x => x.Login(passkeys[0])).Should().Throw<InvalidOperationException>();
         _ = created.User!.AddService("Created");
         created.Save();
         created.Close();

         IDatabase opened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = opened.Invoking(x => x.Login(UnitTestsHelper.GetRandomString())).Should().Throw<InvalidOperationException>();
         _ = opened.User!.AddService("Opened");
         opened.Save();
         opened.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Services.Select(x => x.ServiceName).Should().BeEquivalentTo("Created", "Opened");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A second login starts while the first one stretches its passkey: it is refused,
       * and the vault opens with the passkeys of the first one.
       */
      public void Case09_LoginDuringAnotherLogin_IsRefused()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         UnitTestsHelper.CreateTestDatabase(passkeys).Close();

         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = _openDatabase(cryptographyCenter);
         Exception? refusal = null;
         cryptographyCenter.SlowHashing = () =>
         {
            cryptographyCenter.SlowHashing = null;
            Thread second = new(() =>
            {
               try
               {
                  _ = database.Login(UnitTestsHelper.GetRandomString());
               }
               catch (InvalidOperationException ex)
               {
                  refusal = ex;
               }
            });
            second.Start();
            _ = second.Join(_timeout);
         };

         _ = database.Login(passkeys[0]).Should().BeNull();
         _ = refusal.Should().NotBeNull();
         _ = database.Login(passkeys[1]).Should().NotBeNull();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      // As the vault file does at its size limit: neither the activity log nor the
      // database can be written.
      private static void _refuseForSize(object value)
      {
         if (value is ActivityCenter or User)
         {
            throw new VaultFullException();
         }
      }

      private static void _createVaultWithUnsavedChanges(string[] passkeys, [CallerMemberName] string username = "")
      {
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys, username);
         _ = database.User!.AddService("Pending");
         database.Close();
      }

      private static IDatabase _openDatabase(ICryptographyCenter? cryptographyCenter = null,
         ISerializationCenter? serializationCenter = null,
         [CallerMemberName] string username = "")
         => Database.Open(cryptographyCenter ?? UnitTestsHelper.CryptographyCenter,
            serializationCenter ?? UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(username),
            username);
   }
}
