using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class SettingsUnitTests
   {
      [TestMethod]
      /*
       * ShowPasswordDelay is persisted through Save / Open like the other settings.
      */
      public void Case01_ShowPasswordDelay_RoundTrip()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         database.User!.Settings.ShowPasswordDelay = 12;
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Settings.ShowPasswordDelay.Should().Be(12);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Lowering NumberOfOldPasswordToKeep immediately prunes existing history
       * rather than waiting for the next password change.
      */
      public void Case02_NumberOfOldPasswordToKeep_PrunesExistingHistory()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.NumberOfOldPasswordToKeep = 0;

         IService service = database.User.AddService("RetentionService");
         IAccount account = service.AddAccount("Account", UnitTestsHelper.Ids("id@test"), "p0");
         Account concrete = (Account)account;
         concrete.Passwords[DateTime.Now.AddDays(-4)] = ProtectedSecret.Protect("p1");
         concrete.Passwords[DateTime.Now.AddDays(-3)] = ProtectedSecret.Protect("p2");
         concrete.Passwords[DateTime.Now.AddDays(-2)] = ProtectedSecret.Protect("p3");
         concrete.Passwords[DateTime.Now.AddDays(-1)] = ProtectedSecret.Protect("p4");

         _ = account.Passwords.Should().HaveCount(5);

         database.User.Settings.NumberOfOldPasswordToKeep = 2;

         _ = account.Passwords.Should().HaveCount(2);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * NumberOfMonthActivitiesToKeep drops old informational entries but keeps
       * activities that still need review.
      */
      public void Case03_NumberOfMonthActivitiesToKeep_PrunesOldActivities()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Database core = (Database)database;
         string username = database.User!.Username;

         Activity oldInfo = new(DateTime.Now.AddYears(-2).Ticks, string.Empty, username, null, null, null, null, null, ActivityEventType.DatabaseSaved, needsReview: false);
         Activity oldReview = new(DateTime.Now.AddYears(-2).Ticks, string.Empty, username, null, null, "PasswordLevel", "1", null, ActivityEventType.LoginFailed, needsReview: true);
         core.ActivityCenter.Activities.Add(oldInfo);
         core.ActivityCenter.Activities.Add(oldReview);

         database.User.Settings.NumberOfMonthActivitiesToKeep = 1;

         IActivity[] remaining = core.ActivityCenter.GetActivitiesOrdered();
         _ = remaining.Should().NotContain(x => x.EventType == ActivityEventType.DatabaseSaved && x.DateTime.Year == oldInfo.DateTime.Year);
         _ = remaining.Should().Contain(x => x.NeedsReview && x.EventType == ActivityEventType.LoginFailed);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Language is stored on the user; empty means "the client's default language".
       */
      public void Case04_Language_RoundTrip()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         _ = database.User!.Settings.Language.Should().BeEmpty();

         database.User.Settings.Language = "fr";
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Settings.Language.Should().Be("fr");

         reopened.User.Settings.Language = string.Empty;
         IActivity? followApp = reopened.Activities?
            .FirstOrDefault(a => a.FieldName == nameof(ISettings.Language));
         _ = followApp.Should().NotBeNull();
         _ = followApp!.FieldValue.Should().Be(ISettings.FollowAppCode);
         reopened.Save();
         reopened.Close();

         IDatabase again = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = again.User!.Settings.Language.Should().BeEmpty();

         again.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Theme is stored on the user; empty means "the client's default theme".
      */
      public void Case05_Theme_RoundTrip()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         _ = database.User!.Settings.Theme.Should().BeEmpty();

         database.User.Settings.Theme = "Light";
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Settings.Theme.Should().Be("Light");

         reopened.User.Settings.Theme = string.Empty;
         IActivity? followApp = reopened.Activities?
            .FirstOrDefault(a => a.FieldName == nameof(ISettings.Theme));
         _ = followApp.Should().NotBeNull();
         _ = followApp!.FieldValue.Should().Be(ISettings.FollowAppCode);
         reopened.Save();
         reopened.Close();

         IDatabase again = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = again.User!.Settings.Theme.Should().BeEmpty();

         again.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The accent color is stored on the user; empty means "the client's default
       * accent color". Left unsaved, a change comes back with the autosave.
      */
      public void Case06_Accent_RoundTrip()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         _ = database.User!.Settings.Accent.Should().BeEmpty();

         database.User.Settings.Accent = "Violet";
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Settings.Accent.Should().Be("Violet");

         reopened.User.Settings.Accent = string.Empty;
         IActivity? followApp = reopened.Activities?
            .FirstOrDefault(a => a.FieldName == nameof(ISettings.Accent));
         _ = followApp.Should().NotBeNull();
         _ = followApp!.FieldValue.Should().Be(ISettings.FollowAppCode);
         reopened.Save();
         reopened.Close();

         IDatabase again = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = again.User!.Settings.Accent.Should().BeEmpty();

         again.User.Settings.Accent = "Pink";
         again.Close();

         IDatabase merged = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         _ = merged.User!.Settings.Accent.Should().Be("Pink");

         merged.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The numeric settings and the account's reminder delay accept 0 (off) up
       * to their bound. Their setters refuse a negative value or one above the
       * bound, and the value stays as it was.
      */
      public void Case07_NumericSettings_RefuseValuesOutOfBounds()
      {
         UnitTestsHelper.ClearTestEnvironment();
         IDatabase database = UnitTestsHelper.CreateTestDatabase();
         ISettings settings = database.User!.Settings;
         IAccount account = database.User.AddService("BoundsService")
            .AddAccount("Account", UnitTestsHelper.Ids("id@test"), "p0");

         (string Name, Action<int> Set, Func<int> Get, int Max)[] bounded =
         [
            (nameof(ISettings.LogoutTimeout), x => settings.LogoutTimeout = x, () => settings.LogoutTimeout, ISettings.MaxLogoutTimeout),
            (nameof(ISettings.CleaningClipboardTimeout), x => settings.CleaningClipboardTimeout = x, () => settings.CleaningClipboardTimeout, ISettings.MaxCleaningClipboardTimeout),
            (nameof(ISettings.ShowPasswordDelay), x => settings.ShowPasswordDelay = x, () => settings.ShowPasswordDelay, ISettings.MaxShowPasswordDelay),
            (nameof(ISettings.NumberOfOldPasswordToKeep), x => settings.NumberOfOldPasswordToKeep = x, () => settings.NumberOfOldPasswordToKeep, ISettings.MaxNumberOfOldPasswordToKeep),
            (nameof(ISettings.NumberOfMonthActivitiesToKeep), x => settings.NumberOfMonthActivitiesToKeep = x, () => settings.NumberOfMonthActivitiesToKeep, ISettings.MaxNumberOfMonthActivitiesToKeep),
            (nameof(IAccount.PasswordUpdateReminderDelay), x => account.PasswordUpdateReminderDelay = x, () => account.PasswordUpdateReminderDelay, IAccount.MaxPasswordUpdateReminderDelay),
         ];

         foreach ((string name, Action<int> set, Func<int> get, int max) in bounded)
         {
            set(max);
            _ = get().Should().Be(max, name);
            set(0);
            _ = get().Should().Be(0, name);
            set(1);

            int[] refusedValues = [-1, max + 1, int.MinValue, int.MaxValue];

            foreach (int refused in refusedValues)
            {
               _ = FluentActions.Invoking(() => set(refused)).Should().Throw<ArgumentOutOfRangeException>(name);
               _ = get().Should().Be(1, name);
            }
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault file can hold any number: the serializer fills the properties
       * directly (a file from another build, or edited by hand). Login brings each
       * numeric setting and each reminder delay back within its bounds: a negative
       * value turns the feature off, a value above the bound takes the bound.
      */
      public void Case08_StoredValuesOutOfBounds_AreBoundedAtLogin()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService service = database.User!.AddService("BoundsService");
         Account low = (Account)service.AddAccount("Low", UnitTestsHelper.Ids("low@test"), "p0");
         Account high = (Account)service.AddAccount("High", UnitTestsHelper.Ids("high@test"), "p1");

         Settings stored = ((Database)database).User!.Settings;
         stored.LogoutTimeout = int.MaxValue;
         stored.CleaningClipboardTimeout = -1;
         stored.ShowPasswordDelay = int.MinValue;
         stored.NumberOfOldPasswordToKeep = int.MaxValue;
         stored.NumberOfMonthActivitiesToKeep = -5;
         low.PasswordUpdateReminderDelay = -3;
         high.PasswordUpdateReminderDelay = int.MaxValue;
         database.Save();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         ISettings settings = reopened.User!.Settings;
         _ = settings.LogoutTimeout.Should().Be(ISettings.MaxLogoutTimeout);
         _ = settings.CleaningClipboardTimeout.Should().Be(0);
         _ = settings.ShowPasswordDelay.Should().Be(0);
         _ = settings.NumberOfOldPasswordToKeep.Should().Be(ISettings.MaxNumberOfOldPasswordToKeep);
         _ = settings.NumberOfMonthActivitiesToKeep.Should().Be(0);
         _ = reopened.SessionLeftTime.Should().BeInRange((ISettings.MaxLogoutTimeout * 60) - 60, ISettings.MaxLogoutTimeout * 60);

         IAccount[] accounts = [.. reopened.User.Services.Single().Accounts];
         _ = accounts.Single(x => x.Label == "Low").PasswordUpdateReminderDelay.Should().Be(0);
         _ = accounts.Single(x => x.Label == "High").PasswordUpdateReminderDelay.Should().Be(IAccount.MaxPasswordUpdateReminderDelay);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An autosave written by another build can hold values out of bounds:
       * merging it brings them back within their bounds, as a login does.
      */
      public void Case09_AutoSavedValuesOutOfBounds_AreBoundedOnMerge()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IAccount account = database.User!.AddService("BoundsService")
            .AddAccount("Account", UnitTestsHelper.Ids("id@test"), "p0");
         database.Save();

         Database core = (Database)database;
         (string FieldName, int Value, Func<ISettings, int> Read, int Expected)[] settings =
         [
            (nameof(ISettings.LogoutTimeout), int.MaxValue, static x => x.LogoutTimeout, ISettings.MaxLogoutTimeout),
            (nameof(ISettings.CleaningClipboardTimeout), -1, static x => x.CleaningClipboardTimeout, 0),
            (nameof(ISettings.ShowPasswordDelay), int.MaxValue, static x => x.ShowPasswordDelay, ISettings.MaxShowPasswordDelay),
            (nameof(ISettings.NumberOfOldPasswordToKeep), -5, static x => x.NumberOfOldPasswordToKeep, 0),
            (nameof(ISettings.NumberOfMonthActivitiesToKeep), int.MaxValue, static x => x.NumberOfMonthActivitiesToKeep, ISettings.MaxNumberOfMonthActivitiesToKeep),
         ];

         foreach ((string fieldName, int value, Func<ISettings, int> read, _) in settings)
         {
            core.AutoSave.UpdateValue(core.User!.ItemId,
               fieldName: fieldName,
               needsReview: false,
               oldValue: read(core.User.Settings),
               newValue: value,
               readableValue: "out of bounds",
               apply: static _ => { });
         }

         core.AutoSave.UpdateValue(account.ItemId,
            fieldName: nameof(IAccount.PasswordUpdateReminderDelay),
            needsReview: false,
            oldValue: account.PasswordUpdateReminderDelay,
            newValue: -7,
            readableValue: "out of bounds",
            apply: static _ => { });
         database.Close();

         IDatabase merged = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         foreach ((string fieldName, _, Func<ISettings, int> read, int expected) in settings)
         {
            _ = read(merged.User!.Settings).Should().Be(expected, fieldName);
         }

         _ = merged.User!.Services.Single().Accounts.Single().PasswordUpdateReminderDelay.Should().Be(0);
         merged.Close();

         IDatabase saved = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         foreach ((string fieldName, _, Func<ISettings, int> read, int expected) in settings)
         {
            _ = read(saved.User!.Settings).Should().Be(expected, fieldName);
         }

         _ = saved.User!.Services.Single().Accounts.Single().PasswordUpdateReminderDelay.Should().Be(0);

         saved.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }
   }
}
