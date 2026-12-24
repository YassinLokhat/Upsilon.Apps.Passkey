using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Interfaces;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class UserUnitTests
   {
      [TestMethod]
      /*
       * Updating User creates an autosave file and don't update the save file.
      */
      public void Case01_UserUpdateWithoutSaving()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(passkeys);
         databaseCreated.Close();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         string oldDatabaseContent = UnitTestsHelper.ReadFileZipEntry(databaseFile, "database");
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(passkeys, out _);

         string newUsername = UnitTestsHelper.GetRandomString();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         int logoutTimeout = UnitTestsHelper.GetRandomInt(1, 60);
         int cleaningClipboardTimeout = UnitTestsHelper.GetRandomInt(1, 60);

         // When
         databaseLoaded.User.Username = newUsername;
         databaseLoaded.User.Passkeys = newPasskeys;
         databaseLoaded.User.Settings.LogoutTimeout = logoutTimeout;
         databaseLoaded.User.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;

         // Then
         databaseLoaded.User.HasChanged().Should().BeTrue();
         databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Username)).Should().BeTrue();
         databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Passkeys)).Should().BeTrue();
         databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Settings.LogoutTimeout)).Should().BeTrue();
         databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Settings.CleaningClipboardTimeout)).Should().BeTrue();

         // When
         databaseLoaded.Close();

         // Then
         _ = UnitTestsHelper.ReadFileZipEntry(databaseFile, "database").Should().Be(oldDatabaseContent);

         // Finally
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Updating User creates an autosave file,
       * Then Database.Save will save the update in the database file and delete the autosave file,
       * Then Database.Open loads correctly the updated database file.
      */
      public void Case02_UserUpdateThenSaved()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         string oldUsername = UnitTestsHelper.GetUsername();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase();
         string newUsername = "new_" + oldUsername;
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         int logoutTimeout = UnitTestsHelper.GetRandomInt(1, 60);
         int cleaningClipboardTimeout = UnitTestsHelper.GetRandomInt(1, 60);
         Stack<ExpectedActivity> expectedActivities = new();
         Stack<ExpectedActivity> expectedLogAlerts = new();

         // When
         // User.ToString() resolves to Host.Username (open name), not the mutated User.Username.
         string userNameAtChange = databaseCreated.User.ToString();
         databaseCreated.User.Username = newUsername;
         databaseCreated.User.Username = newUsername;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: userNameAtChange, fieldName: nameof(databaseCreated.User.Username), fieldValue: newUsername));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: userNameAtChange, fieldName: nameof(databaseCreated.User.Username), fieldValue: newUsername));
         databaseCreated.User.Passkeys = newPasskeys;
         databaseCreated.User.Passkeys = newPasskeys;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Passkeys), fieldValue: string.Empty));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Passkeys), fieldValue: string.Empty));
         databaseCreated.User.Settings.LogoutTimeout = logoutTimeout;
         databaseCreated.User.Settings.LogoutTimeout = logoutTimeout;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.LogoutTimeout), fieldValue: $"{logoutTimeout}"));
         databaseCreated.User.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         databaseCreated.User.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.CleaningClipboardTimeout), fieldValue: $"{cleaningClipboardTimeout}"));
         databaseCreated.User.Settings.AlertsToNotify = _dupAndReminderNotify;
         databaseCreated.User.Settings.AlertsToNotify = _dupAndReminderNotify;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.AlertsToNotify), fieldValue: _dupAndReminderNotify.ToString()));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.AlertsToNotify), fieldValue: _dupAndReminderNotify.ToString()));
         databaseCreated.Save();
         expectedActivities.Push(ExpectedActivity.DatabaseSaved(databaseCreated.User.ToString()));
         databaseCreated.Close();
         expectedActivities.Push(ExpectedActivity.UserLoggedOut(newUsername));
         expectedActivities.Push(ExpectedActivity.DatabaseClosed(newUsername));
         IDatabase databaseLoaded = Database.Open(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            newUsername);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(newUsername));
         foreach (string passkey in newPasskeys)
         {
            _ = databaseLoaded.Login(passkey);
         }
         expectedActivities.Push(ExpectedActivity.UserLoggedIn(databaseLoaded.User.ToString()));

         // Then
         _ = databaseLoaded.User.Should().NotBeNull();
         _ = databaseLoaded.User.Username.Should().Be(newUsername);
         _ = databaseLoaded.User.Settings.LogoutTimeout.Should().Be(logoutTimeout);
         _ = databaseLoaded.User.Settings.CleaningClipboardTimeout.Should().Be(cleaningClipboardTimeout);

         UnitTestsHelper.LastActivitiesShouldMatch(databaseLoaded, [.. expectedActivities]);
         UnitTestsHelper.LastActivityAlertsShouldMatch(databaseLoaded, [.. expectedLogAlerts]);

         _ = UnitTestsHelper.FlattenCoreAlerts(databaseLoaded).Should().NotBeEmpty();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Updating User creates an autosave file,
       * Then Database.Open loads the database file without the updated data,
       * Then HandleAutoSave updates the database object and the database file,
       * Then Database.Open loads correctly the updated database file.
      */
      public void Case03_UserUpdateButNotSaved_CaseMergeAndSave()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();
         string oldUsername = UnitTestsHelper.GetUsername();
         string[] oldPasskeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(oldPasskeys);
         string newUsername = "new_" + oldUsername;
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         int logoutTimeout = UnitTestsHelper.GetRandomInt(1, 60);
         int cleaningClipboardTimeout = UnitTestsHelper.GetRandomInt(1, 60);
         Stack<ExpectedActivity> expectedActivities = new();
         Stack<ExpectedActivity> expectedLogAlerts = new();

         // When
         string userNameAtChange = databaseCreated.User.ToString();
         databaseCreated.User.Username = newUsername;
         databaseCreated.User.Username = newUsername;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: userNameAtChange, fieldName: nameof(databaseCreated.User.Username), fieldValue: newUsername));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: userNameAtChange, fieldName: nameof(databaseCreated.User.Username), fieldValue: newUsername));
         databaseCreated.User.Passkeys = newPasskeys;
         databaseCreated.User.Passkeys = newPasskeys;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Passkeys), fieldValue: string.Empty));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Passkeys), fieldValue: string.Empty));
         databaseCreated.User.Settings.LogoutTimeout = logoutTimeout;
         databaseCreated.User.Settings.LogoutTimeout = logoutTimeout;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.LogoutTimeout), fieldValue: $"{logoutTimeout}"));
         databaseCreated.User.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         databaseCreated.User.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.CleaningClipboardTimeout), fieldValue: $"{cleaningClipboardTimeout}"));
         databaseCreated.User.Settings.AlertsToNotify = _dupAndReminderNotify;
         databaseCreated.User.Settings.AlertsToNotify = _dupAndReminderNotify;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.AlertsToNotify), fieldValue: _dupAndReminderNotify.ToString()));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.AlertsToNotify), fieldValue: _dupAndReminderNotify.ToString()));

         databaseCreated.Close();
         expectedActivities.Push(ExpectedActivity.UserLoggedOut(oldUsername, withoutSaving: true));
         expectedLogAlerts.Push(ExpectedActivity.UserLoggedOut(oldUsername, withoutSaving: true));
         expectedActivities.Push(ExpectedActivity.DatabaseClosed(oldUsername));
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(oldPasskeys, out IAlert[] alerts, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(oldUsername));
         expectedActivities.Push(ExpectedActivity.UserLoggedIn(oldUsername));
         expectedActivities.Push(ExpectedActivity.AutosaveMerged(databaseLoaded.User.ToString(), ActivityEventType.MergeAndSaveThenRemoveAutoSaveFile));
         expectedLogAlerts.Push(ExpectedActivity.AutosaveMerged(databaseLoaded.User.ToString(), ActivityEventType.MergeAndSaveThenRemoveAutoSaveFile));

         // Then
         _ = databaseLoaded.User.HasChanged().Should().BeFalse();
         _ = databaseLoaded.User.Username.Should().Be(newUsername);
         _ = databaseLoaded.User.Passkeys.Should().BeEquivalentTo(newPasskeys);
         _ = databaseLoaded.User.Settings.LogoutTimeout.Should().Be(logoutTimeout);
         _ = databaseLoaded.User.Settings.CleaningClipboardTimeout.Should().Be(cleaningClipboardTimeout);

         _ = alerts.Should().NotContain(w =>
            w.Kind == AlertKinds.DuplicatedPasswords || w.Kind == AlertKinds.PasswordUpdateReminder);

         // When
         databaseLoaded.Close();
         expectedActivities.Push(ExpectedActivity.UserLoggedOut(newUsername));
         expectedActivities.Push(ExpectedActivity.DatabaseClosed(newUsername));

         databaseLoaded = Database.Open(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            newUsername);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(newUsername));
         foreach (string passkey in newPasskeys)
         {
            _ = databaseLoaded.Login(passkey);
         }
         expectedActivities.Push(ExpectedActivity.UserLoggedIn(databaseLoaded.User.ToString()));

         // Then
         _ = databaseLoaded.User.Username.Should().Be(newUsername);
         _ = databaseLoaded.User.Passkeys.Should().BeEquivalentTo(newPasskeys);
         _ = databaseLoaded.User.Settings.LogoutTimeout.Should().Be(logoutTimeout);
         _ = databaseLoaded.User.Settings.CleaningClipboardTimeout.Should().Be(cleaningClipboardTimeout);

         UnitTestsHelper.LastActivitiesShouldMatch(databaseLoaded, [.. expectedActivities]);
         UnitTestsHelper.LastActivityAlertsShouldMatch(databaseLoaded, [.. expectedLogAlerts]);

         _ = UnitTestsHelper.FlattenCoreAlerts(databaseLoaded).Should().NotBeEmpty();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Updating User creates an autosave file,
       * Then Database.Open loads the database file without the updated data,
       * Then HandleAutoSave updates the database object but not save the database file,
       * Then Database.Open loads correctly the updated database file but tag the data "unsaved".
      */
      public void Case04_UserUpdateButNotSaved_CaseMergeWithoutSaving()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();
         string oldUsername = UnitTestsHelper.GetUsername();
         string[] oldPasskeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(oldPasskeys);
         string newUsername = "new_" + oldUsername;
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         int logoutTimeout = UnitTestsHelper.GetRandomInt(1, 60);
         int cleaningClipboardTimeout = UnitTestsHelper.GetRandomInt(1, 60);
         Stack<ExpectedActivity> expectedActivities = new();
         Stack<ExpectedActivity> expectedLogAlerts = new();

         // When
         string userNameAtChange = databaseCreated.User.ToString();
         databaseCreated.User.Username = newUsername;
         databaseCreated.User.Username = newUsername;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: userNameAtChange, fieldName: nameof(databaseCreated.User.Username), fieldValue: newUsername));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: userNameAtChange, fieldName: nameof(databaseCreated.User.Username), fieldValue: newUsername));
         databaseCreated.User.Passkeys = newPasskeys;
         databaseCreated.User.Passkeys = newPasskeys;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Passkeys), fieldValue: string.Empty));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Passkeys), fieldValue: string.Empty));
         databaseCreated.User.Settings.LogoutTimeout = logoutTimeout;
         databaseCreated.User.Settings.LogoutTimeout = logoutTimeout;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.LogoutTimeout), fieldValue: $"{logoutTimeout}"));
         databaseCreated.User.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         databaseCreated.User.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.CleaningClipboardTimeout), fieldValue: $"{cleaningClipboardTimeout}"));
         databaseCreated.User.Settings.AlertsToNotify = _dupAndReminderNotify;
         databaseCreated.User.Settings.AlertsToNotify = _dupAndReminderNotify;
         expectedActivities.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.AlertsToNotify), fieldValue: _dupAndReminderNotify.ToString()));
         expectedLogAlerts.Push(ExpectedActivity.ItemUpdated(true, username: databaseCreated.User.ToString(), fieldName: nameof(databaseCreated.User.Settings.AlertsToNotify), fieldValue: _dupAndReminderNotify.ToString()));

         databaseCreated.Close();
         expectedActivities.Push(ExpectedActivity.UserLoggedOut(oldUsername, withoutSaving: true));
         expectedLogAlerts.Push(ExpectedActivity.UserLoggedOut(oldUsername, withoutSaving: true));
         expectedActivities.Push(ExpectedActivity.DatabaseClosed(oldUsername));
         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(oldPasskeys, out IAlert[] alerts, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(oldUsername));
         expectedActivities.Push(ExpectedActivity.UserLoggedIn(oldUsername));
         expectedActivities.Push(ExpectedActivity.AutosaveMerged(databaseLoaded.User.ToString(), ActivityEventType.MergeWithoutSavingAndKeepAutoSaveFile));
         expectedLogAlerts.Push(ExpectedActivity.AutosaveMerged(databaseLoaded.User.ToString(), ActivityEventType.MergeWithoutSavingAndKeepAutoSaveFile));

         // Then
         _ = databaseLoaded.User.HasChanged().Should().BeTrue();
         _ = databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Username)).Should().BeTrue();
         _ = databaseLoaded.User.Username.Should().Be(newUsername);
         _ = databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Passkeys)).Should().BeTrue();
         _ = databaseLoaded.User.Passkeys.Should().BeEquivalentTo(newPasskeys);
         _ = databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Settings.LogoutTimeout)).Should().BeTrue();
         _ = databaseLoaded.User.Settings.LogoutTimeout.Should().Be(logoutTimeout);
         _ = databaseLoaded.User.HasChanged(nameof(databaseLoaded.User.Settings.CleaningClipboardTimeout)).Should().BeTrue();
         _ = databaseLoaded.User.Settings.CleaningClipboardTimeout.Should().Be(cleaningClipboardTimeout);

         _ = alerts.Should().NotContain(w =>
            w.Kind == AlertKinds.DuplicatedPasswords || w.Kind == AlertKinds.PasswordUpdateReminder);

         // When
         databaseLoaded.Save();
         expectedActivities.Push(ExpectedActivity.DatabaseSaved(databaseLoaded.User.ToString()));
         databaseLoaded.Close();
         expectedActivities.Push(ExpectedActivity.UserLoggedOut(newUsername));
         expectedActivities.Push(ExpectedActivity.DatabaseClosed(newUsername));

         databaseLoaded = Database.Open(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            newUsername);
         expectedActivities.Push(ExpectedActivity.DatabaseOpened(newUsername));
         foreach (string passkey in newPasskeys)
         {
            _ = databaseLoaded.Login(passkey);
         }
         expectedActivities.Push(ExpectedActivity.UserLoggedIn(databaseLoaded.User.ToString()));

         // Then
         _ = databaseLoaded.User.Username.Should().Be(newUsername);
         _ = databaseLoaded.User.Passkeys.Should().BeEquivalentTo(newPasskeys);
         _ = databaseLoaded.User.Settings.LogoutTimeout.Should().Be(logoutTimeout);
         _ = databaseLoaded.User.Settings.CleaningClipboardTimeout.Should().Be(cleaningClipboardTimeout);

         UnitTestsHelper.LastActivitiesShouldMatch(databaseLoaded, [.. expectedActivities]);
         UnitTestsHelper.LastActivityAlertsShouldMatch(databaseLoaded, [.. expectedLogAlerts]);

         _ = UnitTestsHelper.FlattenCoreAlerts(databaseLoaded).Should().NotBeEmpty();

         // Finally
         databaseLoaded.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * DontMergeAndKeepAutoSaveFile leaves the vault unchanged and keeps the
       * recovery file so a later merge can still apply the edits.
      */
      public void Case05_UserUpdateButNotSaved_CaseDontMergeAndKeep()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string oldUsername = UnitTestsHelper.GetUsername();
         string[] oldPasskeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase databaseCreated = UnitTestsHelper.CreateTestDatabase(oldPasskeys);
         string newUsername = "new_" + oldUsername;

         databaseCreated.User.Username = newUsername;
         databaseCreated.Close();

         IDatabase databaseLoaded = UnitTestsHelper.OpenTestDatabase(oldPasskeys, out _, AutoSaveMergeBehavior.DontMergeAndKeepAutoSaveFile);

         _ = databaseLoaded.User.Username.Should().Be(oldUsername);
         _ = databaseLoaded.User.HasChanged().Should().BeTrue("the recovery file is kept, so pending edits stay dirty");

         databaseLoaded.Close();

         IDatabase merged = UnitTestsHelper.OpenTestDatabase(oldPasskeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         _ = merged.User.Username.Should().Be(newUsername);

         merged.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Assigning an ISettings that is not the Core implementation is rejected.
      */
      public void Case06_SettingsSetter_RejectsUnknownImplementation()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();

         Action assign = () => database.User!.Settings = new ForeignSettings();
         assign.Should().Throw<InvalidCastException>();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Saving new passkeys writes the database and removes the autosave in one
       * commit: the file never holds an autosave sealed with the previous keys,
       * and the vault reopens with the new passkeys with nothing to merge.
      */
      public void Case07_NewPasskeysSaved_LeaveNoAutoSave()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         Database core = (Database)database;
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();

         _ = database.User!.AddService("Pending");
         database.FlushPendingChanges();
         _ = core.FileLocker.Exists(core.AutoSaveFileEntry).Should().BeTrue();

         database.User.Passkeys = newPasskeys;
         database.Save();

         _ = core.FileLocker.Exists(core.AutoSaveFileEntry).Should().BeFalse();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         _ = reopened.Activities!.Should().NotContain(x => x.EventType == ActivityEventType.AutoSaveDiscarded);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Earlier versions could leave the database sealed with new passkeys next
       * to an autosave sealed with the previous ones (a crash between their two
       * writes), and no login could read that autosave. Login now deletes it,
       * records a reviewable activity, and opens the saved database.
      */
      public void Case08_AutoSaveSealedWithOtherPasskeys_IsDiscardedAtLogin()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         _ = database.User!.AddService("Saved");
         database.Close();
         string staleAutoSave = UnitTestsHelper.ReadFileZipEntry(databaseFile, "autosave");

         IDatabase merged = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         merged.User!.Passkeys = newPasskeys;
         merged.Save();
         merged.Close();
         UnitTestsHelper.WriteFileZipEntry(databaseFile, "autosave", staleAutoSave);

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         Database core = (Database)reopened;

         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Saved");
         _ = core.FileLocker.Exists(core.AutoSaveFileEntry).Should().BeFalse();
         _ = reopened.Activities!.Should().Contain(x => x.EventType == ActivityEventType.AutoSaveDiscarded && x.NeedsReview);
         _ = reopened.Activities!.Should().NotContain(x => x.EventType == ActivityEventType.DontMergeAndRemoveAutoSaveFile);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A save that cannot write the vault leaves the session as it was: the
       * same keys, so the autosave stays readable with the passkeys of the
       * file, and the credential change still pending. The next save that can
       * write seals the vault with the new passkeys.
      */
      public void Case09_FailedSave_KeepsTheCurrentKeys()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = Database.Create(cryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            passkeys);
         Database core = (Database)database;
         string[] keys = [.. core.Passkeys];
         cryptographyCenter.AllowedKeys = keys;

         _ = database.User!.AddService("Pending");
         database.User.Passkeys = newPasskeys;

         _ = FluentActions.Invoking(database.Save).Should().Throw<IOException>();
         _ = core.Passkeys.Should().Equal(keys);
         _ = core.User!.CredentialChanged.Should().BeTrue();
         _ = core.AutoSave.Any().Should().BeTrue();
         database.FlushPendingChanges();

         cryptographyCenter.AllowedKeys = null;
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A passkey change made while a save writes the vault, from another
       * thread as a host can, stays pending: that save seals the vault with
       * the keys it derived, and the next one seals it with the new passkeys.
      */
      public async Task Case10_CredentialChangeDuringSave_StaysPending()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            serializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            passkeys);
         Database core = (Database)database;
         _ = database.User!.AddService("Saved");

         Task? change = null;
         serializationCenter.Serializing = value =>
         {
            if (value is not User user
               || change is not null)
            {
               return;
            }

            // The setter counts the change at once, then waits for the save
            // to release the autosave before it records the new passkeys.
            int version = user.CredentialVersion;
            change = Task.Run(() => database.User!.Passkeys = newPasskeys);
            _ = SpinWait.SpinUntil(() => user.CredentialVersion != version, TimeSpan.FromSeconds(10)).Should().BeTrue();
         };

         database.Save();
         serializationCenter.Serializing = null;
         await change!.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

         _ = core.User!.CredentialChanged.Should().BeTrue();
         database.Save();
         _ = core.User!.CredentialChanged.Should().BeFalse();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Saved");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The activity that records a discarded autosave reaches the file before
       * the autosave is deleted: a crash right after that login (nothing
       * pending is written) keeps the trace of the lost changes.
      */
      public void Case11_DiscardedAutoSave_IsTracedBeforeItIsDeleted()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         _ = database.User!.AddService("Saved");
         database.Close();
         string staleAutoSave = UnitTestsHelper.ReadFileZipEntry(databaseFile, "autosave");

         IDatabase merged = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         merged.User!.Passkeys = newPasskeys;
         merged.Save();
         merged.Close();
         UnitTestsHelper.WriteFileZipEntry(databaseFile, "autosave", staleAutoSave);

         IDatabase crashed = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = crashed.User.Should().NotBeNull();
         ((Database)crashed).Close(logCloseEvent: false, loginTimeoutReached: false);

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         Database core = (Database)reopened;

         _ = core.FileLocker.Exists(core.AutoSaveFileEntry).Should().BeFalse();
         _ = reopened.Activities!.Should().ContainSingle(x => x.EventType == ActivityEventType.AutoSaveDiscarded && x.NeedsReview);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Merging an autosave and saving keeps the autosave in the file until
       * the merged database is written: when that save fails, the next login
       * still finds the changes.
      */
      public void Case12_MergeAndSave_FailedSave_KeepsTheAutoSave()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = Database.Create(cryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            passkeys);
         cryptographyCenter.AllowedKeys = [.. ((Database)database).Passkeys];
         _ = database.User!.AddService("Pending");
         database.User.Passkeys = newPasskeys;
         database.Close();

         // The merged changes hold new passkeys: sealing the merged database
         // with them fails, as a write to disk would.
         IDatabase merging = Database.Open(cryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername());
         merging.AutoSaveDetected += (s, e) => e.MergeBehavior = AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile;
         foreach (string passkey in passkeys[..^1])
         {
            _ = merging.Login(passkey);
         }

         _ = FluentActions.Invoking(() => merging.Login(passkeys[^1])).Should().Throw<IOException>();
         merging.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         reopened.Close();

         reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A credential change made while a save stretches the new passkeys fails
       * that save: it would seal the vault with keys of passkeys the user no
       * longer has. Nothing changes, and the next save seals the vault with the
       * latest passkeys.
      */
      public void Case13_CredentialChangeWhileKeysStretch_FailsTheSave()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         string[] latestPasskeys = UnitTestsHelper.GetRandomStringArray();
         SealGuardCryptographyCenter cryptographyCenter = new();
         IDatabase database = Database.Create(cryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            passkeys);
         Database core = (Database)database;
         string[] keys = [.. core.Passkeys];
         _ = database.User!.AddService("Pending");
         database.User.Passkeys = newPasskeys;
         cryptographyCenter.SlowHashing = () =>
         {
            cryptographyCenter.SlowHashing = null;
            database.User!.Passkeys = latestPasskeys;
         };

         _ = FluentActions.Invoking(database.Save).Should().Throw<InvalidOperationException>();
         _ = core.Passkeys.Should().Equal(keys);
         _ = core.User!.CredentialChanged.Should().BeTrue();

         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(latestPasskeys, out _);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A save that starts once a passkey change is counted, but before the
       * new passkeys are stored, derives its keys from the old ones: it must
       * not mark the change as saved, or every later save would seal the
       * vault with those keys while the file holds the new passkeys.
      */
      public void Case14_SaveBeforeNewPasskeysAreStored_LeavesTheChangePending()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            serializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            passkeys);
         Database core = (Database)database;
         _ = database.User!.AddService("Saved");

         // Once the setter has counted the change, it records it in the
         // autosave, which serializes the passkeys: save right there.
         int version = core.User!.CredentialVersion;
         bool saveTried = false;
         serializationCenter.Serializing = _ =>
         {
            if (saveTried
               || core.User!.CredentialVersion == version)
            {
               return;
            }

            saveTried = true;

            try
            {
               database.Save();
            }
            catch (InvalidOperationException)
            {
               // Refusing that save is fine too: the change stays pending.
            }
         };

         database.User.Passkeys = newPasskeys;
         serializationCenter.Serializing = null;

         _ = saveTried.Should().BeTrue();
         _ = core.User!.CredentialChanged.Should().BeTrue();
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Saved");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * New passkeys can be stored after a save derived its keys from the old
       * ones, and before it commits: the vault would hold them sealed with
       * the keys of the old ones. That save fails, even while the setter has
       * not ended; the next one seals the vault with the new passkeys.
      */
      public async Task Case15_SaveWhileNewPasskeysAreStored_FailsTheSave()
      {
         // Only reached by a test that fails: a loaded machine can take several
         // seconds to stretch the passkeys.
         TimeSpan timeout = TimeSpan.FromSeconds(60);

         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string[] newPasskeys = UnitTestsHelper.GetRandomStringArray();
         SealGuardCryptographyCenter cryptographyCenter = new();
         HookSerializationCenter serializationCenter = new();
         IDatabase database = Database.Create(cryptographyCenter,
            serializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            passkeys);
         Database core = (Database)database;
         string[] keys = [.. core.Passkeys];
         _ = database.User!.AddService("Saved");

         // Hold the setter once it has counted the change, before it stores the
         // new passkeys, then once they are stored, while it records its
         // activity.
         int version = core.User!.CredentialVersion;
         int setterThread = 0;
         using ManualResetEventSlim counted = new();
         using ManualResetEventSlim store = new();
         using ManualResetEventSlim stored = new();
         using ManualResetEventSlim release = new();
         serializationCenter.Serializing = _ =>
         {
            if (Environment.CurrentManagedThreadId == Volatile.Read(ref setterThread)
               && core.User!.CredentialVersion != version)
            {
               counted.Set();
               _ = store.Wait(timeout);
            }
         };
         cryptographyCenter.EncryptingAsymmetrically = () =>
         {
            if (Environment.CurrentManagedThreadId == Volatile.Read(ref setterThread))
            {
               stored.Set();
               _ = release.Wait(timeout);
            }
         };

         Task change = Task.Run(() =>
         {
            Volatile.Write(ref setterThread, Environment.CurrentManagedThreadId);
            database.User!.Passkeys = newPasskeys;
         });
         _ = counted.Wait(timeout).Should().BeTrue();

         // The save stretches the old passkeys: the new ones are stored
         // meanwhile.
         cryptographyCenter.SlowHashing = () =>
         {
            store.Set();
            _ = stored.Wait(timeout).Should().BeTrue();
         };

         _ = FluentActions.Invoking(database.Save).Should().Throw<InvalidOperationException>();
         _ = change.IsCompleted.Should().BeFalse();
         cryptographyCenter.SlowHashing = null;
         serializationCenter.Serializing = null;
         release.Set();
         await change.WaitAsync(timeout).ConfigureAwait(false);

         _ = core.Passkeys.Should().Equal(keys);
         _ = core.User!.CredentialChanged.Should().BeTrue();
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(newPasskeys, out _);
         _ = reopened.User.Should().NotBeNull();
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Saved");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      private static readonly AlertKindList _dupAndReminderNotify = new(
      [
         AlertKinds.DuplicatedPasswords,
         AlertKinds.PasswordUpdateReminder,
      ]);

      private sealed class ForeignSettings : ISettings
      {
         public int LogoutTimeout { get; set; }
         public int CleaningClipboardTimeout { get; set; }
         public int ShowPasswordDelay { get; set; }
         public int NumberOfOldPasswordToKeep { get; set; }
         public int NumberOfMonthActivitiesToKeep { get; set; }
         public AlertKindList AlertsToNotify { get; set; } = new([]);
         public string Language { get; set; } = string.Empty;
         public string Theme { get; set; } = string.Empty;
         public string Accent { get; set; } = string.Empty;
      }
   }
}
