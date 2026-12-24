using FluentAssertions;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class FlushPendingChangesUnitTests
   {
      // Only reached by a test that fails: long enough for a loaded machine.
      private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);

      [TestMethod]
      /*
       * FlushPendingChanges writes the debounced autosave entry immediately, and
       * a host can copy a complete vault while the session keeps it open.
      */
      public void Case01_FlushPendingChanges_WritesAutoSaveReadableWhileOpen()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         string snapshot = Path.GetTempFileName();

         try
         {
            _ = database.User!.AddService(UnitTestsHelper.GetRandomString());
            database.FlushPendingChanges();

            using (FileStream source = new(UnitTestsHelper.ComputeDatabaseFilePath(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (FileStream target = File.Create(snapshot))
            {
               source.CopyTo(target);
            }

            using ZipArchive archive = ZipFile.OpenRead(snapshot);
            _ = archive.GetEntry("autosave").Should().NotBeNull();
         }
         finally
         {
            database.Close();
            File.Delete(snapshot);
            UnitTestsHelper.ClearTestEnvironment();
         }
      }

      [TestMethod]
      /*
       * Without a logged-in user, FlushPendingChanges is a no-op.
      */
      public void Case02_FlushPendingChanges_AfterCloseDoesNotThrow()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray());
         database.Close();

         database.Invoking(x => x.FlushPendingChanges()).Should().NotThrow();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Closing twice (or closing after Delete) is a no-op: DatabaseClosed is
       * raised once and nothing is written to the released file.
      */
      public void Case03_Close_IsIdempotentAfterCloseAndDelete()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase closed = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray());
         int closedEvents = 0;
         closed.DatabaseClosed += (_, _) => closedEvents++;

         closed.Close();
         closed.Invoking(x => x.Close()).Should().NotThrow();
         _ = closedEvents.Should().Be(1);
         UnitTestsHelper.ClearTestEnvironment();

         IDatabase deleted = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray());
         deleted.Delete();
         deleted.Invoking(x => x.Close()).Should().NotThrow();
         _ = File.Exists(UnitTestsHelper.ComputeDatabaseFilePath()).Should().BeFalse();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An edit the timer is already writing is pending too: the flush returns
       * once that write has ended, so a host that copies the file right after
       * gets the edit.
      */
      public void Case04_FlushPendingChanges_WaitsForAWriteAlreadyStarted()
      {
         UnitTestsHelper.ClearTestEnvironment();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(serializationCenter, UnitTestsHelper.GetRandomStringArray());

         _runDuringTheWrite<AutoSave>(serializationCenter,
            edit: () => _ = database.User!.AddService("Pending"),
            action: database.FlushPendingChanges);

         _ = _readEntry("autosave").Should().NotBeNull();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault closed while the timer is writing its autosave waits for that
       * write: the next login finds the edit, which is only in the file by then.
      */
      public void Case05_Close_WaitsForAWriteAlreadyStarted()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(serializationCenter, passkeys);

         _runDuringTheWrite<AutoSave>(serializationCenter,
            edit: () => _ = database.User!.AddService("Pending"),
            action: database.Close);
         _ = ((Database)database).AutoSave.Changes.Should().BeEmpty();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A closing vault keeps its user and its keys until a write the timer has
       * already started has ended: that write still needs them.
      */
      public void Case06_Close_KeepsTheKeysUntilAWriteAlreadyStartedEnds()
      {
         UnitTestsHelper.ClearTestEnvironment();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(serializationCenter, UnitTestsHelper.GetRandomStringArray());
         Database core = (Database)database;

         // An activity alone: an edit would also write the autosave, on whose
         // lock the close may wait first.
         _runDuringTheWrite<ActivityCenter>(serializationCenter,
            edit: () => core.ActivityCenter.AddActivity(itemId: string.Empty,
               username: core.Username,
               serviceName: null,
               accountName: null,
               fieldName: null,
               fieldValue: null,
               parentName: null,
               eventType: ActivityEventType.DatabaseSaved,
               needsReview: false),
            action: () => core.Close(logCloseEvent: false, loginTimeoutReached: false),
            meanwhile: () =>
            {
               _ = core.User.Should().NotBeNull();
               _ = core.Passkeys.Should().NotBeEmpty();
            });

         _ = core.User.Should().BeNull();
         _ = core.Passkeys.Should().BeEmpty();
         _ = core.ActivityCenter.Activities.Should().BeEmpty();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault deleted while the timer is writing its activity log leaves
       * nothing behind: no vault, no session lock, no temp file.
      */
      public void Case07_Delete_DuringAnActivityWrite_LeavesNoFile()
      {
         UnitTestsHelper.ClearTestEnvironment();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(serializationCenter, UnitTestsHelper.GetRandomStringArray());

         _runDuringTheWrite<ActivityCenter>(serializationCenter,
            edit: () => _ = database.User!.AddService("Pending"),
            action: database.Delete);

         _ = Directory.GetFiles(UnitTestsHelper.ComputeDatabaseFileDirectory()).Should().BeEmpty();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A write that finds the keys of a closing vault already dropped is
       * refused, not stored unencrypted: the file keeps the autosave it had, and
       * the next login reads it.
      */
      public void Case08_WriteCaughtByAClose_IsNeverStoredInClear()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(serializationCenter, passkeys);
         Database core = (Database)database;

         _ = database.User!.AddService("Pending");
         database.FlushPendingChanges();
         string? autoSave = _readEntry("autosave");
         _ = autoSave.Should().NotBeNull();

         // The write below holds the file: the close, started during it, drops
         // its keys, then waits to release the file.
         Task? close = null;
         serializationCenter.Serializing = value =>
         {
            if (value is not ActivityCenter
               || close is not null)
            {
               return;
            }

            close = Task.Run(() => core.Close(logCloseEvent: false, loginTimeoutReached: false));
            _ = SpinWait.SpinUntil(() => core.Passkeys.Length == 0, _timeout).Should().BeTrue();

            _ = FluentActions.Invoking(() => ((IAutoSaveHost)core).SaveAutoSave(core.AutoSave)).Should().ThrowExactly<InvalidOperationException>();
         };

         core.ActivityCenter.Flush();
         _ = close!.Wait(_timeout).Should().BeTrue();

         _ = _readEntry("autosave").Should().Be(autoSave);

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault closed by another thread while a save writes its last entry: the
       * close waits, and the save ends normally.
      */
      public void Case09_Save_EndsNormallyWhenTheVaultClosesMeanwhile()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(serializationCenter, passkeys);
         Database core = (Database)database;
         int saveCount = 0;
         database.DatabaseSaved += (_, _) => saveCount++;

         _ = database.User!.AddService("Saved");
         database.FlushPendingChanges();

         // A save writes the activity log before the vault, and again after it.
         // The close, started during that last write, keeps the user until it has
         // ended.
         int logWriteCount = 0;
         Task? close = null;
         serializationCenter.Serializing = value =>
         {
            if (value is not ActivityCenter
               || ++logWriteCount != 2)
            {
               return;
            }

            close = Task.Run(() => core.Close(logCloseEvent: false, loginTimeoutReached: false));
            _ = close.Wait(TimeSpan.FromMilliseconds(200)).Should().BeFalse();
            _ = core.User.Should().NotBeNull();
         };

         database.Save();
         _ = close!.Wait(_timeout).Should().BeTrue();

         _ = saveCount.Should().Be(1);

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Saved");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A save writes the activity log before the vault, and again after it. When
       * the first write fails, so does the save, and every change stays pending.
       * When the second one does, the vault is saved already: the save ends
       * normally. Either way the entries stay pending too: the next flush puts them
       * in the file.
      */
      public void Case10_FlushPendingChanges_WritesTheLogASaveCouldNot()
      {
         UnitTestsHelper.ClearTestEnvironment();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = _createDatabase(serializationCenter, UnitTestsHelper.GetRandomStringArray());
         int saveCount = 0;
         database.DatabaseSaved += (_, _) => saveCount++;

         foreach (bool vaultWritten in new[] { false, true })
         {
            bool logRefused = !vaultWritten;
            serializationCenter.Serializing = value =>
            {
               logRefused |= value is User;

               if (logRefused
                  && value is ActivityCenter)
               {
                  throw new IOException("simulated failure");
               }
            };

            _ = database.User!.AddService($"Vault written: {vaultWritten}");
            Action save = database.Save;

            if (vaultWritten)
            {
               _ = save.Should().NotThrow();
            }
            else
            {
               _ = save.Should().Throw<IOException>();
            }

            _ = saveCount.Should().Be(vaultWritten ? 1 : 0);
            _ = database.User.HasChanged().Should().Be(!vaultWritten);
            string? log = _readEntry("activity");

            serializationCenter.Serializing = null;
            database.FlushPendingChanges();
            _ = _readEntry("activity").Should().NotBe(log);
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      /// <summary>
      /// Makes <paramref name="edit"/>, holds the timer's write of
      /// <typeparamref name="TEntry"/> as a slow disk would, and checks that
      /// <paramref name="action"/>, started meanwhile, returns only once that write
      /// has ended.
      /// </summary>
      private static void _runDuringTheWrite<TEntry>(HookSerializationCenter serializationCenter, Action edit, Action action, Action? meanwhile = null)
      {
         using ManualResetEventSlim writing = new(false);
         using ManualResetEventSlim started = new(false);
         using ManualResetEventSlim release = new(false);
         serializationCenter.Serializing = value =>
         {
            if (value is TEntry)
            {
               writing.Set();
               _ = release.Wait(_timeout);
            }
         };

         edit();
         _ = writing.Wait(_timeout).Should().BeTrue();

         Task running = Task.Run(() =>
         {
            started.Set();
            action();
         });

         try
         {
            _ = started.Wait(_timeout).Should().BeTrue();
            _ = running.Wait(TimeSpan.FromMilliseconds(200)).Should().BeFalse();
            meanwhile?.Invoke();
         }
         finally
         {
            release.Set();
         }

         _ = running.Wait(_timeout).Should().BeTrue();
         serializationCenter.Serializing = null;
      }

      private static IDatabase _createDatabase(HookSerializationCenter serializationCenter, string[] passkeys, [CallerMemberName] string username = "")
         => Database.Create(UnitTestsHelper.CryptographyCenter,
            serializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(username),
            username,
            passkeys);

      /// <summary>
      /// Reads an entry as stored, or <see langword="null"/> without one. Shares
      /// every access, so it also works while a session holds the file.
      /// </summary>
      private static string? _readEntry(string fileEntry, [CallerMemberName] string username = "")
      {
         using FileStream file = new(UnitTestsHelper.ComputeDatabaseFilePath(username), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
         using ZipArchive archive = new(file, ZipArchiveMode.Read);

         if (archive.GetEntry(fileEntry) is not { } entry)
         {
            return null;
         }

         using StreamReader reader = new(entry.Open());
         return reader.ReadToEnd();
      }
   }
}
