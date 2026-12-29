using FluentAssertions;
using System.IO.Compression;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class DatabaseUnitTests
   {
      [TestMethod]
      /*
       * Database.Create creates an empty database file,
       * Then Database.Dispose releases correctly the database file,
       * Then Database.Open loads correctly the database file,
       * Then Database.Delete deletes correctly the database file.
      */
      public void Case01_DatabaseCreationOpenDelete()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         Stack<ExpectedActivity> expectedActivities = new();

         UnitTestsHelper.ClearTestEnvironment();

         // When
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         expectedActivities.Push(ExpectedActivity.DatabaseCreated(databaseCreated.User.ToString()));

         // Then
         _ = databaseCreated.DatabaseFile.Should().Be(databaseFile);
         _ = File.Exists(databaseCreated.DatabaseFile).Should().BeTrue();

         _ = databaseCreated.User.Should().NotBeNull();
         _ = databaseCreated.User.Username.Should().Be(username);

         _ = databaseCreated.User.Settings.LogoutTimeout.Should().Be(0);
         _ = databaseCreated.User.Settings.CleaningClipboardTimeout.Should().Be(0);

         // When
         databaseCreated.Close();
         expectedActivities.Push(ExpectedActivity.UserLoggedOut(username));
         expectedActivities.Push(ExpectedActivity.DatabaseClosed(username));

         // Then
         _ = databaseCreated.User.Should().BeNull();
         _ = File.Exists(databaseFile).Should().BeTrue();

         // When
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(databaseLoaded.User.ToString()));
         expectedActivities.Push(ExpectedActivity.UserLoggedIn(databaseLoaded.User.ToString()));

         // Then
         _ = databaseLoaded.Should().NotBeNull();
         _ = databaseLoaded.DatabaseFile.Should().Be(databaseFile);
         _ = File.Exists(databaseLoaded.DatabaseFile).Should().BeTrue();

         _ = databaseLoaded.User.Should().NotBeNull();
         _ = databaseLoaded.User.Username.Should().Be(username);

         _ = databaseLoaded.User.Settings.LogoutTimeout.Should().Be(0);
         _ = databaseLoaded.User.Settings.CleaningClipboardTimeout.Should().Be(0);

         UnitTestsHelper.LastActivitiesShouldMatch(databaseLoaded, [.. expectedActivities]);

         // When
         databaseLoaded.Delete();

         // Then
         _ = databaseCreated.User.Should().BeNull();
         _ = File.Exists(databaseFile).Should().BeFalse();

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Database.Create throws an error if the database file already exists.
      */
      public void Case02_DatabaseCreationButAlreadyExists()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase();
         databaseCreated.Close();
         IOException exception = null;
         IDatabase newDatabase = null;

         // When
         Action act = new(() =>
         {
            try
            {
               newDatabase = UnitTestsHelper.CreateTestDatabase();
            }
            catch (IOException ex)
            {
               exception = ex;
               throw;
            }
         });

         // Then
         _ = act.Should().Throw<IOException>();
         _ = newDatabase.Should().BeNull();
         _ = exception.Should().NotBeNull();
         _ = exception.Message.Should().Be($"'{UnitTestsHelper.ComputeDatabaseFilePath()}' database file already exists");

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Database.Open throws an error if the database file is already opened,
       * Then Database.Open works again after Database.Dispose released the database file.
      */
      public void Case03_DatabaseOpenButAlreadyOpened()
      {
         // Given
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         IOException exception = null;
         IDatabase databaseLoaded = null;

         // When
         Action act = new(() =>
         {
            try
            {
               databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
            }
            catch (IOException ex)
            {
               exception = ex;
               throw;
            }
         });

         // Then
         _ = act.Should().Throw<IOException>();
         _ = databaseLoaded.Should().BeNull();
         _ = exception.Should().NotBeNull();

         // When
         databaseCreated.Close();
         exception = null;
         act = new(() =>
         {
            try
            {
               databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
            }
            catch (IOException ex)
            {
               exception = ex;
               throw;
            }
         });

         // Then
         _ = act.Should().NotThrow<IOException>();
         _ = exception.Should().BeNull();
         _ = databaseLoaded.Should().NotBeNull();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Database.Login don't return any User if wrong passkeys is provided.
      */
      public void Case04_DatabaseOpenButWrongPasskeysProvided()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] wrongPasskeys = [.. passkeys];
         int wrongKeyIndex = UnitTestsHelper.GetRandomInt(passkeys.Length);
         wrongPasskeys[wrongKeyIndex] = UnitTestsHelper.GetRandomString();
         Stack<ExpectedActivity> expectedActivities = new();
         Stack<ExpectedActivity> expectedLogAlerts = new();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         // When
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(wrongPasskeys, out _);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(username));
         for (int i = wrongKeyIndex; i < wrongPasskeys.Length; i++)
         {
            ExpectedActivity failed = ExpectedActivity.LoginFailed(username, $"{wrongKeyIndex + 1}");
            expectedActivities.Push(failed);
            expectedLogAlerts.Push(failed);
         }

         // Then
         _ = databaseLoaded.User.Should().BeNull();

         // When
         databaseLoaded.Close();
         expectedActivities.Push(ExpectedActivity.DatabaseClosed(username));
         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(username));
         expectedActivities.Push(ExpectedActivity.UserLoggedIn(username));

         // Then
         UnitTestsHelper.LastActivitiesShouldMatch(databaseLoaded, [.. expectedActivities]);
         UnitTestsHelper.LastActivityAlertsShouldMatch(databaseLoaded, [.. expectedLogAlerts]);

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Database autmatically closes when timeout reached and Database.DatabaseClosed event rized with the correct eventarg.
      */
      public void Case05_DatabaseAutoLogout()
      {
         // Given
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         bool closedDueToTimeout = false;

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         database.DatabaseClosed += (s, e) => { closedDueToTimeout = e.LoginTimeoutReached; };

         database.User.Settings.LogoutTimeout = 1;
         database.Save();

         // When
         for (int i = 0; !closedDueToTimeout && i < 300; i++)
         {
            Thread.Sleep(500);
         }

         // Then
         _ = closedDueToTimeout.Should().BeTrue();

         // When
         database = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then
         _ = database.Activities.FirstOrDefault(x => x.Username == username
            && x.EventType == ActivityEventType.LoginSessionTimeoutReached
            && x.NeedsReview).Should().NotBeNull();

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A database created and closed normally opens without any tampering alert,
       * Then stripping the activity-log signature is detected on the next login.
      */
      public void Case06_ActivityLogTamperingIsDetected()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         // When (untampered)
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (no tampering detected)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered).Should().BeFalse();

         // When (tampered: the sealed signature is stripped from the log)
         databaseLoaded.Close();
         UnitTestsHelper.TamperActivityLogSignature(databaseFile);
         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (tampering detected and flagged for review)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered
            && x.NeedsReview).Should().BeTrue();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Truncating (rolling back) the sealed portion of the activity log is
       * detected on the next login: the stored list becomes shorter than the
       * count it claims to have sealed.
      */
      public void Case07_ActivityLogTruncationIsDetected()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         // When (untampered)
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (no tampering detected)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered).Should().BeFalse();

         // When (tampered: one sealed entry is removed from the log)
         databaseLoaded.Close();
         UnitTestsHelper.TamperActivityLogTruncate(databaseFile);
         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (tampering detected and flagged for review)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered
            && x.NeedsReview).Should().BeTrue();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Substituting the log's public key is detected on the next login: the
       * private key anchoring verification (held in the tamper-proof database)
       * no longer matches the public key stored in the log.
      */
      public void Case08_ActivityLogKeySubstitutionIsDetected()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         // When (untampered)
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (no tampering detected)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered).Should().BeFalse();

         // When (tampered: the log's public key is swapped for an attacker's)
         databaseLoaded.Close();
         UnitTestsHelper.TamperActivityLogPublicKey(databaseFile);
         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (tampering detected and flagged for review)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered
            && x.NeedsReview).Should().BeTrue();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Reordering the sealed entries is detected on the next login: the
       * signature no longer matches the canonical content it was computed over,
       * even though nothing was added or removed.
      */
      public void Case09_ActivityLogReorderingIsDetected()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         // When (untampered)
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (no tampering detected)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered).Should().BeFalse();

         // When (tampered: two sealed entries are swapped)
         databaseLoaded.Close();
         UnitTestsHelper.TamperActivityLogReorder(databaseFile);
         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (tampering detected and flagged for review)
         _ = databaseLoaded.Activities.Any(x => x.Username == username
            && x.EventType == ActivityEventType.ActivityLogTampered
            && x.NeedsReview).Should().BeTrue();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The asynchronous entry points drive the very same pipeline as their
       * synchronous twins: CreateAsync then SaveAsync persist an update, and
       * OpenAsync followed by one LoginAsync per passkey reads it back.
      */
      public async Task Case10_AsynchronousEntryPointsRoundTrip()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();

         // When
         IDatabase databaseCreated = await Database.CreateAsync(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         databaseCreated.User.Settings.AlertsToNotify = new AlertKindList([]);
         databaseCreated.User.Settings.NumberOfOldPasswordToKeep = 7;

         await databaseCreated.SaveAsync();
         databaseCreated.Close();

         IDatabase databaseLoaded = await Database.OpenAsync(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username);

         IUser? user = null;

         foreach (string passkey in passkeys)
         {
            user = await databaseLoaded.LoginAsync(passkey);
         }

         // Then
         _ = user!.Should().NotBeNull();
         _ = user!.Username.Should().Be(username);
         _ = user!.Settings.NumberOfOldPasswordToKeep.Should().Be(7);

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Only the last LoginAsync call, once every passkey has been provided in
       * order, returns the user: the progressive stack behaves exactly as the
       * synchronous Login does.
      */
      public async Task Case11_AsynchronousLoginIsProgressive()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(3);
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();

         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         IDatabase databaseLoaded = await Database.OpenAsync(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username);

         // When / Then
         for (int i = 0; i < passkeys.Length - 1; i++)
         {
            _ = (await databaseLoaded.LoginAsync(passkeys[i])).Should().BeNull();
         }

         _ = (await databaseLoaded.LoginAsync(passkeys[^1])).Should().NotBeNull();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Concurrent field edits (autosave + activity mutations) racing with
       * explicit Flush calls must not throw and must leave a consistent
       * recovery state after a final Flush + reopen with merge.
      */
      public void Case12_ConcurrentEditsAndFlush_DoNotCorruptAutosaveOrActivity()
      {
         // Given
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         UnitTestsHelper.ClearTestEnvironment();

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Database databaseCore = (Database)database;
         IUser user = database.User!;
         user.Settings.AlertsToNotify = new AlertKindList([]);

         IService service = user.AddService("ConcurrentService");
         IAccount account = service.AddAccount(UnitTestsHelper.Ids("id@test.te"), "initial-password");
         database.Save();

         const int editorCount = 3;
         const int editsPerEditor = 40;
         using Barrier start = new(editorCount + 1);

         // When: each worker gets its own thread (LongRunning) so the barrier cannot
         // starve the pool; a failure in any of them surfaces through WaitAll.
         Task[] editors = [.. Enumerable.Range(0, editorCount).Select(editorIndex => Task.Factory.StartNew(() =>
         {
            start.SignalAndWait();

            for (int n = 0; n < editsPerEditor; n++)
            {
               account.Notes = $"notes-{editorIndex}-{n}";
               account.Label = $"label-{editorIndex}-{n}";
            }
         }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))];

         Task flusher = Task.Factory.StartNew(() =>
         {
            start.SignalAndWait();

            for (int n = 0; n < editsPerEditor; n++)
            {
               databaseCore.AutoSave.Flush();
               databaseCore.ActivityCenter.Flush();
               _ = database.HasChanged(string.Empty);
               _ = database.Activities;
            }
         }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

         Action waitAll = () => Task.WaitAll([.. editors, flusher]);

         // Then � no torn-enumeration / collection-modified exceptions
         _ = waitAll.Should().NotThrow();
         _ = database.HasChanged(string.Empty).Should().BeTrue();

         databaseCore.AutoSave.Flush();
         databaseCore.ActivityCenter.Flush();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         IAccount reopenedAccount = reopened.User!.Services.Single().Accounts.Single();

         _ = reopenedAccount.Notes.Should().StartWith("notes-");
         _ = reopenedAccount.Label.Should().StartWith("label-");
         _ = reopened.Activities.Should().NotBeEmpty();

         // Finally
         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Database.Open refuses a file whose unencrypted KDF header was weakened
       * below the accepted floor, and releases the file lock so a later open
       * of a restored header can succeed.
      */
      public void Case13_DatabaseOpenRejectsWeakKdfHeader()
      {
         // Given
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         UnitTestsHelper.TamperKdfHeaderIterations(databaseFile, iterations: 1);

         // When / Then
         Action openWeak = () => UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         openWeak.Should().Throw<InsufficientKdfParametersException>()
            .WithMessage("*iterations*");

         // Restore a sufficient work factor (still wrong for the ciphertext, but
         // enough to pass the floor) and confirm the lock was released.
         UnitTestsHelper.TamperKdfHeaderIterations(databaseFile, iterations: 1_000_000);

         IDatabase databaseLoaded = null;
         Action openRestored = () => databaseLoaded = Database.Open(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            UnitTestsHelper.GetUsername());
         openRestored.Should().NotThrow();
         databaseLoaded.Should().NotBeNull();

         // Finally
         databaseLoaded!.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Login with the correct passkeys against a corrupted database entry must
       * throw CorruptedSourceException (not return null as WrongPassword does).
      */
      public void Case14_LoginWithCorruptedDatabaseThrows()
      {
         // Given
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         UnitTestsHelper.TamperDatabaseEntryCorrupt(databaseFile);

         IDatabase databaseLoaded = Database.Open(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            UnitTestsHelper.GetUsername());

         // When / Then � wrong passkey stays soft (null); corruption must throw.
         Action loginCorrupt = () =>
         {
            foreach (string passkey in passkeys)
            {
               _ = databaseLoaded.Login(passkey);
            }
         };
         loginCorrupt.Should().Throw<CorruptedSourceException>();
         databaseLoaded.User.Should().BeNull();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Create rejects a missing dependency rather than building a half-initialized vault.
      */
      public void Case15_CreateRejectsNullDependencies()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         Action missingCrypto = () => Database.Create(null!,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            "user",
            ["a"]);
         missingCrypto.Should().Throw<ArgumentNullException>();

         Action missingPasskeys = () => Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            "user",
            null!);
         missingPasskeys.Should().Throw<ArgumentNullException>();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Delete / Import / Export require a logged-in user; after Close they throw.
      */
      public void Case16_MutatingApisRequireLoggedInUser()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         database.Close();

         Action delete = () => database.Delete();
         delete.Should().Throw<NullValueException>();

         Action import = () => database.ImportFromFile("missing.json");
         import.Should().Throw<NullValueException>();

         Action export = () => database.ExportToFile("out.json");
         export.Should().Throw<NullValueException>();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * CleaningClipboardTimeout scrubs only secrets registered via
       * RememberClipboardSecret (recently copied), not the full vault. One copied
       * twice is kept once.
      */
      public void Case17_ClipboardTimeoutScrubsPasswords()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         FakeClipboardManager clipboard = new();

         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            clipboard,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         IService service = database.User!.AddService("ClipService");
         _ = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "clipboard-secret");
         _ = service.AddAccount("Other", UnitTestsHelper.Ids("other@test"), "never-copied-secret");

         User user = (User)database.User;
         user.Settings.CleaningClipboardTimeout = 1;
         database.User.RememberClipboardSecret("clipboard-secret");
         database.User.RememberClipboardSecret("clipboard-secret");
         user.ResetTimer();
         _ = user.Settings.CleaningClipboardTimeout.Should().Be(1);

         DateTime deadline = DateTime.UtcNow.AddSeconds(20);
         while (clipboard.RemoveAllOccurrenceCallCount == 0 && DateTime.UtcNow < deadline)
         {
            Thread.Sleep(200);
         }

         _ = clipboard.RemoveAllOccurrenceCallCount.Should().BeGreaterThan(0);
         _ = clipboard.LastRemoveList.Should().Equal("clipboard-secret");

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * SessionLeftTime is LogoutTimeout in minutes, converted to seconds.
      */
      public void Case18_SessionLeftTimeTracksLogoutTimeout()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();

         database.User!.Settings.LogoutTimeout = 5;
         ((User)database.User).ResetTimer();

         _ = database.SessionLeftTime.Should().Be(5 * 60);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Clearing NeedsReview and saving must survive logout / login: the flag lives
       * in the encrypted activity payload, not only in the in-memory objects.
      */
      public void Case19_NeedsReviewCleared_PersistsAcrossReopen()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] wrongPasskeys = [.. passkeys];
         wrongPasskeys[0] = UnitTestsHelper.GetRandomString();

         IDatabase created = UnitTestsHelper.CreateTestDatabase(passkeys);
         created.Close();

         IDatabase failed = UnitTestsHelper.OpenTestDatabase(wrongPasskeys, out _);
         _ = failed.User.Should().BeNull();
         failed.Close();

         IDatabase database = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         IActivity[] failedLogins = [.. database.Activities!
            .Where(x => x.EventType == ActivityEventType.LoginFailed)];
         _ = failedLogins.Should().NotBeEmpty();
         _ = failedLogins.Should().OnlyContain(x => x.NeedsReview);

         foreach (IActivity activity in failedLogins)
         {
            activity.NeedsReview = false;
         }

         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.Activities!
            .Where(x => x.EventType == ActivityEventType.LoginFailed)
            .Should().OnlyContain(x => !x.NeedsReview);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * When the closing flush fails (here: the vault was rewritten externally),
       * Close still surfaces the error but tears the session down: DatabaseClosed
       * is raised and the file handle / sibling .lock are released, so the vault
       * can be reopened without restarting the process. The event carries the
       * error too: after an auto-logout, no host code gets it from Close.
      */
      public void Case20_CloseReleasesVaultWhenFlushFails(bool isAutoLogout)
      {
         // Both rows run at the same time: each needs its own vault.
         string username = $"{UnitTestsHelper.GetUsername()}_{isAutoLogout}";
         UnitTestsHelper.ClearTestEnvironment(username);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath(username);

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys, username);
         LogoutEventArgs? told = null;
         database.DatabaseClosed += (_, e) => told = e;

         File.SetLastWriteTimeUtc(databaseFile, File.GetLastWriteTimeUtc(databaseFile).AddMinutes(-5));

         Action close = () => ((Database)database).Close(logCloseEvent: true, loginTimeoutReached: isAutoLogout);
         ExternalVaultReplacedException failure = close.Should().Throw<ExternalVaultReplacedException>().Which;
         _ = told.Should().NotBeNull();
         _ = told!.Failure.Should().BeSameAs(failure);
         _ = told.LoginTimeoutReached.Should().Be(isAutoLogout);
         _ = database.User.Should().BeNull();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, username: username);
         _ = reopened.User.Should().NotBeNull();

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment(username);
      }

      [TestMethod]
      /*
       * SessionLeftTime is derived from a wall-clock deadline set by ResetTimer,
       * so it tracks elapsed time (and expires after a background freeze)
       * rather than counting timer ticks.
      */
      public void Case21_SessionLeftTimeFollowsWallClockDeadline()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();

         database.User!.Settings.LogoutTimeout = 5;
         DateTime start = DateTime.UtcNow;
         ((User)database.User).ResetTimer();

         Thread.Sleep(TimeSpan.FromMilliseconds(2500));
         DateTime deadline = DateTime.UtcNow.AddSeconds(5);
         while (database.SessionLeftTime == 5 * 60 && DateTime.UtcNow < deadline)
         {
            Thread.Sleep(100);
         }

         int elapsed = (int)Math.Floor((DateTime.UtcNow - start).TotalSeconds);
         int? left = database.SessionLeftTime;
         _ = left.Should().BeLessThan(5 * 60);
         _ = left.Should().BeInRange((5 * 60) - elapsed - 1, (5 * 60) - 1);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A picked file that is not a vault (document pickers accept any type)
       * fails as CorruptedSourceException, and the file and its sibling .lock
       * are released so another file can be picked or this one deleted.
      */
      public void Case22_OpenNonVaultFile_ThrowsCorruptedSourceAndReleasesTheFile()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         _ = Directory.CreateDirectory(Path.GetDirectoryName(databaseFile)!);
         File.WriteAllText(databaseFile, "not a zip archive");

         Action open = () => UnitTestsHelper.OpenTestDatabase(UnitTestsHelper.GetRandomStringArray(), out _);
         _ = open.Should().Throw<CorruptedSourceException>();

         _ = File.Exists(databaseFile + ".lock").Should().BeFalse();
         Action delete = () => File.Delete(databaseFile);
         _ = delete.Should().NotThrow();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * After a substitution of the log's public key, login puts the vault's own
       * key back before writing anything: the tampering alert and every later
       * entry are encrypted with the vault's key, so the attacker can read only
       * the entry written before login, which the vault keeps as a row to review.
      */
      public void Case23_ActivityLogKeySubstitution_RestoresTheVaultKey()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();
         string vaultPublicKey = UnitTestsHelper.ReadActivityLogPublicKey(databaseFile);

         // When (the log's public key is swapped for an attacker's)
         UnitTestsHelper.TamperActivityLogPublicKey(databaseFile, out string attackerPrivateKey);
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (one readable alert, and the entry written before login with the
         // attacker's key kept as an unreadable row, both flagged for review)
         Activity[] tampered = [.. databaseLoaded.Activities!.OfType<Activity>()
            .Where(x => x.EventType == ActivityEventType.ActivityLogTampered)];
         _ = tampered.Should().OnlyContain(x => x.NeedsReview && x.Username == username);
         _ = tampered.Should().ContainSingle(x => x.UnreadableCiphertext == null);
         string attackerEntry = tampered.Should().ContainSingle(x => x.UnreadableCiphertext != null).Which.UnreadableCiphertext!;

         // When (the session ends)
         databaseLoaded.Close();

         // Then (the vault's key is back, and the attacker reads only the entry
         // written before login)
         _ = UnitTestsHelper.ReadActivityLogPublicKey(databaseFile).Should().Be(vaultPublicKey);
         string[] storedEntries = UnitTestsHelper.ReadActivityLogEntries(databaseFile);
         string[] readableByAttacker = [.. storedEntries
            .Select(x => UnitTestsHelper.TryDecryptActivityLogEntry(x, attackerPrivateKey))
            .OfType<string>()];
         _ = readableByAttacker.Should().ContainSingle();
         _ = new Activity(readableByAttacker[0]).EventType.Should().Be(ActivityEventType.DatabaseOpened);
         _ = storedEntries.Should().Contain(attackerEntry);

         // When (reopened)
         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (the vault reads the alert it recorded, the log verifies again,
         // and the attacker's entry is still flagged)
         tampered = [.. databaseLoaded.Activities!.OfType<Activity>()
            .Where(x => x.EventType == ActivityEventType.ActivityLogTampered)];
         _ = tampered.Should().HaveCount(2);
         _ = tampered.Should().ContainSingle(x => x.UnreadableCiphertext == null);
         _ = tampered.Should().ContainSingle(x => x.UnreadableCiphertext == attackerEntry);

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An entry the vault cannot read (here: written with another key pair) is
       * shown as an ActivityLogTampered row to review instead of being skipped.
       * It stays stored as is while it needs review, even when other rows are
       * reviewed, or it is unticked and ticked again, before a save. Once
       * reviewed, it is stored as the readable alert it stands for.
      */
      public void Case24_UnreadableActivityEntry_IsKeptAndFlaggedUntilReviewed()
      {
         // Given (an entry written with another key pair, and failed logins)
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] wrongPasskeys = [.. passkeys];
         wrongPasskeys[0] = UnitTestsHelper.GetRandomString();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         UnitTestsHelper.CryptographyCenter.GenerateRandomKeys(out string foreignPublicKey, out _);
         string unreadable = UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically(_activityRow(DateTime.Now.Ticks, username), foreignPublicKey);
         UnitTestsHelper.InjectActivityLogEntry(databaseFile, unreadable);

         IDatabase databaseFailed = UnitTestsHelper.OpenTestDatabase(wrongPasskeys, out _);
         _ = databaseFailed.User.Should().BeNull();
         databaseFailed.Close();

         // When
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (one row to review, in the user's name, holding the stored entry)
         Activity placeholder = databaseLoaded.Activities!.OfType<Activity>()
            .Should().ContainSingle(x => x.EventType == ActivityEventType.ActivityLogTampered).Which;
         _ = placeholder.NeedsReview.Should().BeTrue();
         _ = placeholder.Username.Should().Be(username);
         _ = placeholder.UnreadableCiphertext.Should().Be(unreadable);

         // When (the failed logins are reviewed, and this row is unticked then
         // ticked again, before a save)
         foreach (IActivity failedLogin in databaseLoaded.Activities!.Where(x => x.EventType == ActivityEventType.LoginFailed))
         {
            failedLogin.NeedsReview = false;
         }

         placeholder.NeedsReview = false;
         placeholder.NeedsReview = true;
         databaseLoaded.Save();
         databaseLoaded.Close();

         // Then (the entry is still stored as is)
         _ = UnitTestsHelper.ReadActivityLogEntries(databaseFile).Should().Contain(unreadable);

         // When (reviewed)
         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         databaseLoaded.Activities!.OfType<Activity>()
            .Should().ContainSingle(x => x.UnreadableCiphertext == unreadable).Which.NeedsReview = false;
         databaseLoaded.Save();
         databaseLoaded.Close();

         // Then (the stored entry is replaced by the reviewed alert)
         _ = UnitTestsHelper.ReadActivityLogEntries(databaseFile).Should().NotContain(unreadable);

         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         Activity reviewed = databaseLoaded.Activities!.OfType<Activity>()
            .Should().ContainSingle(x => x.EventType == ActivityEventType.ActivityLogTampered).Which;
         _ = reviewed.NeedsReview.Should().BeFalse();
         _ = reviewed.UnreadableCiphertext.Should().BeNull();
         _ = reviewed.Username.Should().Be(username);

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A save that drops the entries older than the retention period rebuilds
       * the stored log: an entry the vault cannot read survives it, still stored
       * as is and still flagged, while the old entry is gone.
      */
      public void Case25_UnreadableActivityEntry_SurvivesTheRetentionPurge()
      {
         // Given (a vault keeping one month of activity, an entry older than
         // that, and an entry the vault cannot read)
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         long oldTicks = new DateTime(2000, 1, 1).Ticks;

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.User!.Settings.NumberOfMonthActivitiesToKeep = 1;
         databaseCreated.Save();
         databaseCreated.Close();

         string vaultPublicKey = UnitTestsHelper.ReadActivityLogPublicKey(databaseFile);
         UnitTestsHelper.InjectActivityLogEntry(databaseFile, UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically(_activityRow(oldTicks, username), vaultPublicKey));
         UnitTestsHelper.CryptographyCenter.GenerateRandomKeys(out string foreignPublicKey, out _);
         string unreadable = UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically(_activityRow(DateTime.Now.Ticks, username), foreignPublicKey);
         UnitTestsHelper.InjectActivityLogEntry(databaseFile, unreadable);

         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = databaseLoaded.Activities!.Should().Contain(x => x.DateTime.Ticks == oldTicks);

         // When (the save purges the old entry)
         databaseLoaded.Save();
         databaseLoaded.Close();

         // Then
         _ = UnitTestsHelper.ReadActivityLogEntries(databaseFile).Should().Contain(unreadable);

         databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = databaseLoaded.Activities!.Should().NotContain(x => x.DateTime.Ticks == oldTicks);
         _ = databaseLoaded.Activities!.OfType<Activity>()
            .Should().ContainSingle(x => x.UnreadableCiphertext == unreadable).Which.NeedsReview.Should().BeTrue();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Anyone can encrypt an entry with the log's public key, so an entry can
       * decrypt and still have a date that cannot be read: ticks that are
       * missing, not hexadecimal, signed, too long, or that no DateTime can hold.
       * Like an entry that is not a ciphertext at all, each becomes an
       * ActivityLogTampered row to review: login succeeds, and a save that reads
       * every row's date (the retention purge) does not fail.
      */
      public void Case26_MalformedActivityEntries_AreFlaggedWithoutBreakingTheSession()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.User!.Settings.NumberOfMonthActivitiesToKeep = 1;
         databaseCreated.Save();
         databaseCreated.Close();

         string vaultPublicKey = UnitTestsHelper.ReadActivityLogPublicKey(databaseFile);
         string row = _activityRow(DateTime.Now.Ticks, username);
         string columnsAfterTicks = row[row.IndexOf('|', StringComparison.Ordinal)..];
         string[] malformed =
         [
            "not a ciphertext",
            UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically(columnsAfterTicks, vaultPublicKey),
            UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically($"zz-not-hex{columnsAfterTicks}", vaultPublicKey),
            UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically($"-1{columnsAfterTicks}", vaultPublicKey),
            UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically($"1{new string('0', 16)}{columnsAfterTicks}", vaultPublicKey),
            UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically($"FFFFFFFFFFFFFFFF{columnsAfterTicks}", vaultPublicKey),
            UnitTestsHelper.CryptographyCenter.EncryptAsymmetrically($"{long.MaxValue:X}{columnsAfterTicks}", vaultPublicKey),
         ];

         foreach (string entry in malformed)
         {
            UnitTestsHelper.InjectActivityLogEntry(databaseFile, entry);
         }

         // When
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         // Then (login succeeds and each entry is a row to review)
         _ = databaseLoaded.User.Should().NotBeNull();
         Activity[] placeholders = [.. databaseLoaded.Activities!.OfType<Activity>()
            .Where(x => x.UnreadableCiphertext is not null)];
         _ = placeholders.Select(x => x.UnreadableCiphertext).Should().BeEquivalentTo(malformed);
         _ = placeholders.Should().OnlyContain(x => x.EventType == ActivityEventType.ActivityLogTampered && x.NeedsReview);

         // When (a save reads every row's date to purge the old entries)
         Action save = databaseLoaded.Save;

         // Then
         _ = save.Should().NotThrow();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Login puts the vault's own key back before anything that can fail: when
       * a log with a substituted key also holds as many entries as the resource
       * budget allows, the one written when the vault opens makes login fail. The
       * session stays logged out, so closing it writes no entry with the
       * substituted key and does not seal the log.
      */
      public void Case27_ActivityLogKeySubstitution_FailedLoginWritesNothingForTheOtherKey()
      {
         // Given (a log with a substituted key, as long as the resource budget allows)
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         const string filler = "filler";

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();
         string vaultPublicKey = UnitTestsHelper.ReadActivityLogPublicKey(databaseFile);
         int sealedCount = UnitTestsHelper.ReadActivityLogSealedCount(databaseFile);

         UnitTestsHelper.TamperActivityLogPublicKey(databaseFile, out string attackerPrivateKey);
         UnitTestsHelper.InjectActivityLogEntry(databaseFile, filler,
            ResourceBudgets.MaxActivityEntries - UnitTestsHelper.ReadActivityLogEntries(databaseFile).Length);

         // When
         IDatabase databaseLoaded = Database.Open(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username);
         Action login = () =>
         {
            foreach (string passkey in passkeys)
            {
               _ = databaseLoaded.Login(passkey);
            }
         };

         // Then (login fails and the session stays logged out)
         _ = login.Should().Throw<CorruptedSourceException>();
         _ = databaseLoaded.User.Should().BeNull();

         // When
         databaseLoaded.Close();

         // Then (the vault's key is back, the log was not sealed, and the other
         // key reads only the entry written before login)
         _ = UnitTestsHelper.ReadActivityLogPublicKey(databaseFile).Should().Be(vaultPublicKey);
         _ = UnitTestsHelper.ReadActivityLogSealedCount(databaseFile).Should().Be(sealedCount);
         string[] readableByAttacker = [.. UnitTestsHelper.ReadActivityLogEntries(databaseFile)
            .Where(x => x != filler)
            .Select(x => UnitTestsHelper.TryDecryptActivityLogEntry(x, attackerPrivateKey))
            .OfType<string>()];
         _ = readableByAttacker.Should().ContainSingle();
         _ = new Activity(readableByAttacker[0]).EventType.Should().Be(ActivityEventType.DatabaseOpened);

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Before login, the vault holds only the rows written in this session, not
       * the stored log: a row reviewed then (through Activities) must not make
       * the next write rebuild the log from those rows and drop the stored
       * entries.
      */
      public void Case28_ReviewBeforeLogin_KeepsTheStoredLog()
      {
         // Given (a failed login, not followed by a successful one)
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();
         string[] storedEntries = UnitTestsHelper.ReadActivityLogEntries(databaseFile);

         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase([UnitTestsHelper.GetRandomString()], out _);
         _ = databaseLoaded.User.Should().BeNull();

         // When (that failed login is reviewed, then another entry is written)
         databaseLoaded.Activities!.Single(x => x.EventType == ActivityEventType.LoginFailed).NeedsReview = false;
         _ = databaseLoaded.Login(UnitTestsHelper.GetRandomString());
         databaseLoaded.Close();

         // Then (every entry stored before is still there)
         _ = UnitTestsHelper.ReadActivityLogEntries(databaseFile).Should().Contain(storedEntries);

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault whose file cannot be deleted stays open, with its user and its
       * unsaved changes. The deletion goes through once the file is free.
      */
      public void Case29_RefusedDelete_KeepsTheSessionAndItsChanges()
      {
         // Given
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         bool closed = false;
         database.DatabaseClosed += (_, _) => closed = true;
         _ = database.User!.AddService("Pending");

         // When
         using (UnitTestsHelper.RefuseDeletion(databaseFile))
         {
            Action delete = database.Delete;
            _ = delete.Should().Throw<Exception>().Where(ex => ex is IOException || ex is UnauthorizedAccessException);
         }

         // Then
         _ = closed.Should().BeFalse();
         _ = database.User.Should().NotBeNull();

         database.Close();
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = databaseLoaded.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         databaseLoaded.Delete();
         _ = File.Exists(databaseFile).Should().BeFalse();

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      [DoNotParallelize]
      /*
       * Nothing purges the activity log by default. A vault whose log has grown to
       * 60,000 rows still opens, and keeps every one of them. It takes memory: not
       * at the same time as other tests.
      */
      public void Case30_VeryLongActivityLog_StillOpens()
      {
         // Given
         const int rowCount = 60_000;
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase();
         databaseCreated.Close();
         int storedCount = UnitTestsHelper.ReadActivityLogEntries(databaseFile).Length;

         // The length of a row about an account with long names. Nothing reads its
         // content before the login.
         UnitTestsHelper.InjectActivityLogEntry(databaseFile, new string('x', 1_200), rowCount);

         // When
         IDatabase databaseLoaded = Database.Open(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            UnitTestsHelper.GetUsername());
         databaseLoaded.Close();

         // Then (the opening and the close are recorded too)
         _ = UnitTestsHelper.ReadActivityLogEntries(databaseFile).Should().HaveCount(storedCount + rowCount + 2);

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A file of a few KB can hold what no session writes: a log six times as long
       * once written again, in characters JSON escapes, or more entries than the
       * limit. A header, copied at each write, could take the room of the rest.
       * Opening the vault fails before it writes to the file, and releases it.
      */
      public void Case31_ForgedFile_ThrowsCorruptedSourceAndReleasesIt()
      {
         // Given
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();

         byte[] intact = File.ReadAllBytes(databaseFile);

         (string Name, Action Forge)[] forgeries =
         [
            ("a log to escape", () => UnitTestsHelper.InjectUnescapedActivityLogEntry(databaseFile, new string('+', (int)(ResourceBudgets.MaxEntryDecodedBytes / 6)))),
            ("too many entries", () => UnitTestsHelper.InjectActivityLogEntry(databaseFile, string.Empty, ResourceBudgets.MaxActivityEntries)),
            ("a long header", () => UnitTestsHelper.PadHeader(databaseFile, (int)ResourceBudgets.MaxHeaderStoredBytes)),
         ];

         foreach ((string name, Action forge) in forgeries)
         {
            File.WriteAllBytes(databaseFile, intact);
            forge();
            byte[] forged = File.ReadAllBytes(databaseFile);

            // When
            Action open = () => UnitTestsHelper.OpenTestDatabase(passkeys, out _);

            // Then
            _ = open.Should().Throw<CorruptedSourceException>(name);
            _ = File.ReadAllBytes(databaseFile).Should().Equal(forged, name);
            _ = File.Exists(databaseFile + ".lock").Should().BeFalse(name);
         }

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Creating or opening a vault writes to its file at once. When the disk refuses that
       * write, nobody gets a vault to close: the file and its sibling .lock are released,
       * so the vault can be opened again without restarting the process.
      */
      public void Case32_RefusedFirstWrite_ReleasesTheFile()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         HookSerializationCenter fullDisk = new() { Serializing = static _ => throw new IOException("full") };

         UnitTestsHelper.ClearTestEnvironment();

         // When (creating)
         Action create = () => Database.Create(UnitTestsHelper.CryptographyCenter,
            fullDisk,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         // Then
         _ = create.Should().Throw<IOException>().WithMessage("full");
         _ = File.Exists(databaseFile + ".lock").Should().BeFalse();
         Action delete = () => File.Delete(databaseFile);
         _ = delete.Should().NotThrow();

         // When (opening)
         UnitTestsHelper.CreateTestDatabase(passkeys).Close();
         Action open = () => Database.Open(UnitTestsHelper.CryptographyCenter,
            fullDisk,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username);

         // Then
         _ = open.Should().Throw<IOException>().WithMessage("full");
         _ = File.Exists(databaseFile + ".lock").Should().BeFalse();
         IDatabase database = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = database.User.Should().NotBeNull();

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Another program put its own file in place of the vault: deleting the vault
       * would delete that file. It is refused, and the session goes on with its
       * unsaved changes. Once the vault is back in its place, it can be deleted.
      */
      public void Case33_DeleteReplacedVault_LeavesTheOtherFile()
      {
         // Given
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         LogoutEventArgs? told = null;
         database.DatabaseClosed += (_, e) => told = e;
         _ = database.User!.AddService("Pending");

         // Or the timer writes it later, and the file changes its date again.
         database.FlushPendingChanges();
         DateTime ours = File.GetLastWriteTimeUtc(databaseFile);
         File.SetLastWriteTimeUtc(databaseFile, ours.AddMinutes(-5));

         // When
         Action delete = database.Delete;
         _ = delete.Should().Throw<ExternalVaultReplacedException>();

         // Then
         _ = File.Exists(databaseFile).Should().BeTrue();
         _ = told.Should().BeNull();
         _ = database.User!.HasChanged().Should().BeTrue();

         // When
         File.SetLastWriteTimeUtc(databaseFile, ours);
         database.Delete();

         // Then
         _ = File.Exists(databaseFile).Should().BeFalse();
         _ = told.Should().NotBeNull();
         _ = told!.Failure.Should().BeNull();

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * Earlier versions imported a file with null values, and the vault could not
       * be shown any more. It opens again, whether the import was saved or still in
       * the autosave: a null text is empty, a null old password is gone, null
       * alerts are the default ones, and everything else is there.
      */
      public void Case34_NullValuesFromAnEarlierImport_AreRepairedAtLogin(bool isSaved)
      {
         // Given (a session that writes null in place of a marker)
         const string marker = "NullMarker";
         // Both rows run at the same time: each needs its own vault.
         string username = $"{UnitTestsHelper.GetUsername()}_{isSaved}";
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter center = new()
         {
            Rewriting = static text => text.Replace($"\"{marker}\"", "null", StringComparison.Ordinal),
         };

         UnitTestsHelper.ClearTestEnvironment(username);
         IDatabase damaged = Database.Create(UnitTestsHelper.CryptographyCenter,
            center,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(username),
            username,
            passkeys);
         IService service = damaged.User!.AddService("Service");
         IAccount labelled = service.AddAccount(marker, [new Identifier(IdentifierType.Username, marker)], "0000");
         labelled.Notes = marker;
         IAccount changed = service.AddAccount("Changed", [], marker);
         changed.Password = "1111";
         IAccount unchanged = service.AddAccount("Unchanged", [], "2222");
         unchanged.Notes = "kept";
         service.Notes = marker;

         if (isSaved)
         {
            damaged.User.Settings.Language = marker;
            damaged.User.Settings.Theme = marker;
            damaged.User.Settings.Accent = marker;
            damaged.User.Settings.AlertsToNotify = new AlertKindList([marker]);
            center.Rewriting = static text => text
               .Replace($"\"{marker}\"", "null", StringComparison.Ordinal)
               .Replace("\"AlertsToNotify\": [\n      null\n    ]", "\"AlertsToNotify\": null", StringComparison.Ordinal)
               .Replace("\"AlertsToNotify\": [\r\n      null\r\n    ]", "\"AlertsToNotify\": null", StringComparison.Ordinal);
            damaged.Save();
         }

         damaged.Close();

         // When
         IDatabase repaired = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile, username);

         // Then
         IService read = repaired.User!.Services.Single();
         _ = read.Notes.Should().BeEmpty();
         IAccount[] accounts = [.. read.Accounts];
         _ = accounts.Should().HaveCount(3);
         _ = accounts[0].Label.Should().BeEmpty();
         _ = accounts[0].Notes.Should().BeEmpty();
         _ = accounts[0].Identifiers.Single().Value.Should().BeEmpty();
         _ = accounts[0].Password.Should().Be("0000");
         _ = accounts[1].Password.Should().Be("1111");
         _ = accounts[1].Passwords.Values.Should().Equal("1111");
         _ = accounts[2].Notes.Should().Be("kept");
         _ = accounts[2].Password.Should().Be("2222");
         _ = repaired.User.Settings.Language.Should().BeEmpty();
         _ = repaired.User.Settings.Theme.Should().BeEmpty();
         _ = repaired.User.Settings.Accent.Should().BeEmpty();
         _ = repaired.User.Settings.AlertsToNotify.Should().Equal(AlertKindList.Default);

         // Finally
         repaired.Close();
         UnitTestsHelper.ClearTestEnvironment(username);
      }

      [TestMethod]
      /*
       * An unsaved import whose current password is null in the history only: the
       * password that came with the account stays.
      */
      public void Case35_NullCurrentPasswordInTheHistory_KeepsThePassword()
      {
         // Given (the change of the history is the last one that holds the password)
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter center = new()
         {
            Rewriting = static text => text.StartsWith('{') && !text.Contains("\"Label\"", StringComparison.Ordinal)
               ? text.Replace(": \"0000\"", ": null", StringComparison.Ordinal)
               : text,
         };

         UnitTestsHelper.ClearTestEnvironment();
         IDatabase damaged = Database.Create(UnitTestsHelper.CryptographyCenter,
            center,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            username,
            passkeys);
         _ = damaged.User!.AddService("Service").AddAccount("Account", [], "0000");
         damaged.Close();

         // When
         IDatabase repaired = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);

         // Then
         IAccount account = repaired.User!.Services.Single().Accounts.Single();
         _ = account.Password.Should().Be("0000");
         _ = account.Passwords.Values.Should().Equal("0000");

         // When
         account.Password = "1111";
         repaired.EditHistory.Undo();

         // Then
         _ = account.Password.Should().Be("0000");

         // Finally
         repaired.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault whose header or activity log is missing, or is no longer what a
       * session writes, fails to open as CorruptedSourceException, like any other
       * damaged one, and the file is released. So does an archive whose list of
       * entries is damaged.
      */
      public void Case36_DamagedHeaderOrLog_ThrowsCorruptedSourceAndReleasesIt()
      {
         // Given
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();

         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.CreateTestDatabase().Close();
         byte[] intact = File.ReadAllBytes(databaseFile);

         List<(string Name, Action Damage)> damages = [("the list of entries", () => _damageArchive(databaseFile, "PK\u0001\u0002"u8, 0))];
         foreach (string entry in new[] { "database", "activity", "header" })
         {
            damages.Add(($"{entry}: compressed data", () => _damageArchive(databaseFile, System.Text.Encoding.ASCII.GetBytes(entry), entry.Length)));
         }

         damages.Add(("header: no salt", () => UnitTestsHelper.WriteEntryText(databaseFile, "header", """{ "Salt": null }""")));
         damages.Add(("activity: null rows", () => UnitTestsHelper.WriteEntryText(databaseFile, "activity", """{ "ActivityList": null }""")));
         damages.Add(("activity: no key", () => UnitTestsHelper.WriteEntryText(databaseFile, "activity", "{}")));

         foreach (string entry in new[] { "header", "activity" })
         {
            damages.Add(($"{entry}: not JSON", () => UnitTestsHelper.WriteEntryText(databaseFile, entry, "damaged")));
            damages.Add(($"{entry}: null", () => UnitTestsHelper.WriteEntryText(databaseFile, entry, "null")));
            damages.Add(($"{entry}: another shape", () => UnitTestsHelper.WriteEntryText(databaseFile, entry, "[]")));
            damages.Add(($"{entry}: missing", () => _deleteEntry(databaseFile, entry)));
         }

         foreach ((string name, Action damage) in damages)
         {
            File.WriteAllBytes(databaseFile, intact);
            damage();

            // When
            Action open = () => UnitTestsHelper.OpenTestDatabase([], out _);

            // Then
            _ = open.Should().Throw<CorruptedSourceException>(name);
            _ = File.Exists(databaseFile + ".lock").Should().BeFalse(name);
         }

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      private static void _deleteEntry(string databaseFile, string entry)
      {
         using ZipArchive archive = ZipFile.Open(databaseFile, ZipArchiveMode.Update);
         archive.GetEntry(entry)!.Delete();
      }

      // Overwrites 4 bytes at an offset from the first place that holds the mark.
      private static void _damageArchive(string databaseFile, ReadOnlySpan<byte> mark, int offset)
      {
         byte[] content = File.ReadAllBytes(databaseFile);
         content.AsSpan(content.AsSpan().IndexOf(mark) + offset, 4).Fill(0xFF);
         File.WriteAllBytes(databaseFile, content);
      }

      // Plaintext of a well-formed log entry, as the vault writes one.
      private static string _activityRow(long ticks, string username)
         => new Activity(ticks,
            itemId: string.Empty,
            username,
            serviceName: null,
            accountName: null,
            fieldName: null,
            fieldValue: null,
            parentName: null,
            ActivityEventType.UserLoggedIn,
            needsReview: false).ToString();
   }
}
