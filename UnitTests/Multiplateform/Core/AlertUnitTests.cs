using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;
using Upsilon.Apps.Passkey.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class AlertUnitTests
   {
      // VaultSecuritySettings also reports when no accounts enable duplicate /
      // reminder / leaked monitoring; tests that assert a clean posture must
      // keep those kinds enabled alongside VaultSecuritySettings.
      private static readonly AlertKindList SecurityPostureNotify = new(
      [
         AlertKinds.VaultSecuritySettings,
         AlertKinds.DuplicatedPasswords,
         AlertKinds.PasswordUpdateReminder,
         AlertKinds.PasswordLeaked,
      ]);

      [TestMethod]
      /*
       * Accounts that share a password raise DuplicatedPasswords when at
       * least one of them opted in; accounts with unique passwords do not.
      */
      public void Case01_DuplicatedPasswordsAlert()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.DuplicatedPasswords]);

         IService service = database.User.AddService("DupService");
         IAccount sharedA = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "shared-secret");
         IAccount sharedB = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "shared-secret");
         IAccount unique = service.AddAccount("C", UnitTestsHelper.Ids("c@test"), "unique-secret");
         sharedA.Options = AccountOption.WarnIfDuplicatedPassword;
         sharedB.Options = AccountOption.None;
         unique.Options = AccountOption.WarnIfDuplicatedPassword;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.DuplicatedPasswords, database.Save);

         IAccountsAlert duplicate = alerts.OfType<IAccountsAlert>()
            .Single(w => w.Kind == AlertKinds.DuplicatedPasswords);
         _ = duplicate.Accounts.Should().BeEquivalentTo([sharedA, sharedB]);
         _ = duplicate.Accounts.Should().NotContain(unique);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An expired password history raises PasswordUpdateReminder; a
       * freshly dated one does not.
      */
      public void Case02_PasswordUpdateReminderAlert()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.PasswordUpdateReminder]);

         IService service = database.User.AddService("ExpiryService");
         IAccount stale = service.AddAccount("Stale", UnitTestsHelper.Ids("stale@test"), "stale-password");
         IAccount fresh = service.AddAccount("Fresh", UnitTestsHelper.Ids("fresh@test"), "fresh-password");
         stale.Options = AccountOption.None;
         fresh.Options = AccountOption.None;
         stale.PasswordUpdateReminderDelay = 3;
         fresh.PasswordUpdateReminderDelay = 3;

         Account staleConcrete = (Account)stale;
         staleConcrete.Passwords.Clear();
         staleConcrete.Passwords[DateTime.Now.AddMonths(-6)] = ProtectedSecret.Protect("stale-password");

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.PasswordUpdateReminder, database.Save);

         IAccountsAlert reminder = alerts.OfType<IAccountsAlert>()
            .Single(w => w.Kind == AlertKinds.PasswordUpdateReminder);
         _ = reminder.Accounts.Should().Contain(stale);
         _ = reminder.Accounts.Should().NotContain(fresh);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A password the factory reports as leaked raises PasswordLeaked
       * only for accounts that opted into leak checks, and stamps PasswordLeaked.
      */
      public void Case03_PasswordLeakedAlert()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         FakePasswordFactory factory = new();
         factory.MarkLeaked("pwned-password");

         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            factory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.PasswordLeaked]);

         IService service = database.User.AddService("LeakService");
         IAccount watched = service.AddAccount("Watched", UnitTestsHelper.Ids("watched@test"), "pwned-password");
         IAccount ignored = service.AddAccount("Ignored", UnitTestsHelper.Ids("ignored@test"), "pwned-password");
         IAccount safe = service.AddAccount("Safe", UnitTestsHelper.Ids("safe@test"), "safe-password");
         watched.Options = AccountOption.WarnIfPasswordLeaked;
         ignored.Options = AccountOption.None;
         safe.Options = AccountOption.WarnIfPasswordLeaked;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.PasswordLeaked, database.Save);

         IAccountsAlert leaked = alerts.OfType<IAccountsAlert>()
            .Single(w => w.Kind == AlertKinds.PasswordLeaked);
         _ = leaked.Accounts.Should().Contain(watched);
         _ = leaked.Accounts.Should().NotContain(ignored);
         _ = leaked.Accounts.Should().NotContain(safe);
         _ = ((Account)watched).PasswordLeaked.Should().BeTrue();
         _ = ((Account)safe).PasswordLeaked.Should().BeFalse();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Zeroed protective timers raise VaultSecuritySettings with the matching
       * issue flags; enabling the timers clears those issues.
      */
      public void Case04_VaultSecuritySettings_DisabledTimers()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = SecurityPostureNotify;
         database.User.Settings.LogoutTimeout = 0;
         database.User.Settings.CleaningClipboardTimeout = 0;
         database.User.Settings.ShowPasswordDelay = 0;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.VaultSecuritySettings, database.Save);

         IVaultSecuritySettingsAlert posture = alerts.OfType<IVaultSecuritySettingsAlert>().Single();
         _ = posture.Issues.Should().HaveFlag(SecuritySettingsIssue.AutoLogoutDisabled);
         _ = posture.Issues.Should().HaveFlag(SecuritySettingsIssue.ClipboardCleaningDisabled);
         _ = posture.Issues.Should().HaveFlag(SecuritySettingsIssue.QrAutoCloseDisabled);
         _ = posture.Issues.Should().NotHaveFlag(SecuritySettingsIssue.NoAccountLeakCheck);
         _ = posture.Issues.Should().NotHaveFlag(SecuritySettingsIssue.NoAccountDuplicateCheck);
         _ = posture.Issues.Should().NotHaveFlag(SecuritySettingsIssue.NoAccountWeakPasswordCheck);
         _ = posture.Issues.Should().NotHaveFlag(SecuritySettingsIssue.NoAccountUpdateReminder);

         database.User.Settings.LogoutTimeout = 5;
         database.User.Settings.CleaningClipboardTimeout = 30;
         database.User.Settings.ShowPasswordDelay = 5000;

         IAlert[] cleared = UnitTestsHelper.WaitForAlerts(database, database.Save);
         _ = cleared.Should().NotContain(w => w.Kind == AlertKinds.VaultSecuritySettings);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Per monitoring kind: warn only when zero accounts opted in. One account
       * with leak checks clears NoAccountLeakCheck even if another account
       * leaves leak checks off; duplicate / reminder stay warned until some
       * account enables them.
      */
      public void Case05_VaultSecuritySettings_PerAccountMonitoringGaps()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = SecurityPostureNotify;
         database.User.Settings.LogoutTimeout = 5;
         database.User.Settings.CleaningClipboardTimeout = 30;
         database.User.Settings.ShowPasswordDelay = 5000;

         IService service = database.User.AddService("Unmonitored");
         IAccount account = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "secret");
         account.Options = AccountOption.None;
         account.PasswordUpdateReminderDelay = 0;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.VaultSecuritySettings, database.Save);

         IVaultSecuritySettingsAlert posture = alerts.OfType<IVaultSecuritySettingsAlert>().Single();
         _ = posture.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountLeakCheck);
         _ = posture.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountDuplicateCheck);
         _ = posture.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountWeakPasswordCheck);
         _ = posture.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountUpdateReminder);

         // Two accounts with leak, still zero duplicate / weak / reminder → warn only those.
         account.Options = AccountOption.WarnIfPasswordLeaked;
         IAccount alsoLeaked = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "other-secret");
         alsoLeaked.Options = AccountOption.WarnIfPasswordLeaked;
         alsoLeaked.PasswordUpdateReminderDelay = 0;

         IAlert[] afterLeak = UnitTestsHelper.WaitForAlerts(database, database.Save);
         IVaultSecuritySettingsAlert still = afterLeak.OfType<IVaultSecuritySettingsAlert>().Single();
         _ = still.Issues.Should().NotHaveFlag(SecuritySettingsIssue.NoAccountLeakCheck);
         _ = still.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountDuplicateCheck);
         _ = still.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountWeakPasswordCheck);
         _ = still.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountUpdateReminder);

         // A third account without leak does not revive NoAccountLeakCheck.
         IAccount uncovered = service.AddAccount("C", UnitTestsHelper.Ids("c@test"), "third-secret");
         uncovered.Options = AccountOption.None;
         IAlert[] mixed = UnitTestsHelper.WaitForAlerts(database, database.Save);
         IVaultSecuritySettingsAlert mixedPosture = mixed.OfType<IVaultSecuritySettingsAlert>().Single();
         _ = mixedPosture.Issues.Should().NotHaveFlag(SecuritySettingsIssue.NoAccountLeakCheck);
         _ = mixedPosture.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountDuplicateCheck);
         _ = mixedPosture.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountWeakPasswordCheck);
         _ = mixedPosture.Issues.Should().HaveFlag(SecuritySettingsIssue.NoAccountUpdateReminder);

         account.Options = AccountOption.WarnIfPasswordLeaked
            | AccountOption.WarnIfDuplicatedPassword
            | AccountOption.WarnIfWeakPassword;
         account.PasswordUpdateReminderDelay = 6;

         IAlert[] cleared = UnitTestsHelper.WaitForAlerts(database, database.Save);
         _ = cleared.Should().NotContain(w => w.Kind == AlertKinds.VaultSecuritySettings);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Fewer than RecommendedPasskeyCount onion layers raises InsufficientPasskeys.
      */
      public void Case06_InsufficientPasskeysAlert()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.InsufficientPasskeys]);

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.InsufficientPasskeys, database.Save);

         IInsufficientPasskeysAlert insufficient = alerts.OfType<IInsufficientPasskeysAlert>().Single();
         _ = insufficient.Count.Should().Be(1);
         _ = insufficient.RecommendedMinimum.Should().Be(AlertKinds.RecommendedPasskeyCount);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A short passkey layer raises WeakPasskey after the onion is updated.
      */
      public void Case07_WeakPasskeyAlert()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = ["StrongPasskeyOne!", "StrongPasskeyTwo!"];
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.WeakPasskey]);
         database.User.Passkeys = ["StrongPasskeyOne!", "short"];

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.WeakPasskey, database.Save);

         IWeakPasskeyAlert weak = alerts.OfType<IWeakPasskeyAlert>().Single();
         _ = weak.PasskeyIndexes.Should().Contain(1);
         _ = weak.Issues.Should().HaveFlag(SecretQualityIssue.TooShort);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * ActivityReview severity is the max of per-event severities: import /
       * ItemAdded / autosave merge are Info; export is Critical.
      */
      public void Case08_ActivityReviewSeverity_PerEventMax()
      {
         _ = ActivityReviewAlert.SeverityFor(ActivityEventType.ImportingDataStarted)
            .Should().Be(AlertSeverity.Info);
         _ = ActivityReviewAlert.SeverityFor(ActivityEventType.ItemAdded)
            .Should().Be(AlertSeverity.Info);
         _ = ActivityReviewAlert.SeverityFor(ActivityEventType.MergeAndSaveThenRemoveAutoSaveFile)
            .Should().Be(AlertSeverity.Info);

         _ = ActivityReviewAlert.SeverityFor(ActivityEventType.ItemUpdated)
            .Should().Be(AlertSeverity.Warning);
         _ = ActivityReviewAlert.SeverityFor(ActivityEventType.ItemDeleted)
            .Should().Be(AlertSeverity.Warning);

         _ = ActivityReviewAlert.SeverityFor(ActivityEventType.ExportingDataStarted)
            .Should().Be(AlertSeverity.Critical);
         _ = ActivityReviewAlert.SeverityFor(ActivityEventType.LoginFailed)
            .Should().Be(AlertSeverity.Critical);

         Activity infoOnly = new(1, "id", "u", null, null, null, null, null,
            ActivityEventType.ImportingDataSucceeded, needsReview: true);
         Activity export = new(2, "id", "u", null, null, null, null, null,
            ActivityEventType.ExportingDataSucceeded, needsReview: true);

         _ = new ActivityReviewAlert([infoOnly]).Severity.Should().Be(AlertSeverity.Info);
         _ = new ActivityReviewAlert([infoOnly, export]).Severity.Should().Be(AlertSeverity.Critical);
      }

      [TestMethod]
      /*
       * WeakAccountPassword only includes accounts that opted in via
       * WarnIfWeakPassword (same gating pattern as leak checks).
      */
      public void Case09_WeakAccountPassword_RespectsPerAccountOption()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.WeakAccountPassword]);

         IService service = database.User.AddService("WeakService");
         IAccount watched = service.AddAccount("Watched", UnitTestsHelper.Ids("watched@test"), "Ab1!");
         IAccount ignored = service.AddAccount("Ignored", UnitTestsHelper.Ids("ignored@test"), "Ab1!");
         IAccount strong = service.AddAccount("Strong", UnitTestsHelper.Ids("strong@test"), "Correct-Horse-Battery1");
         watched.Options = AccountOption.WarnIfWeakPassword;
         ignored.Options = AccountOption.None;
         strong.Options = AccountOption.WarnIfWeakPassword;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.WeakAccountPassword, database.Save);

         IAccountsAlert weak = alerts.OfType<IAccountsAlert>()
            .Single(w => w.Kind == AlertKinds.WeakAccountPassword);
         _ = weak.Accounts.Should().Contain(watched);
         _ = weak.Accounts.Should().NotContain(ignored);
         _ = weak.Accounts.Should().NotContain(strong);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Overlapping RefreshAlerts must not leave CoreAlerts empty: the last
       * completed generation publishes, and superseded scans must not wipe it.
      */
      public void Case10_OverlappingRefreshAlerts_KeepsLatestDuplicatedResult()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.DuplicatedPasswords]);

         IService service = database.User.AddService("RaceService");
         IAccount a = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "shared-secret");
         IAccount b = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "shared-secret");
         a.Options = AccountOption.WarnIfDuplicatedPassword;
         b.Options = AccountOption.WarnIfDuplicatedPassword;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(
            database,
            AlertKinds.DuplicatedPasswords,
            () =>
            {
               database.RefreshAlerts();
               database.RefreshAlerts();
               database.RefreshAlerts();
            });

         IAccountsAlert duplicate = alerts.OfType<IAccountsAlert>()
            .Single(w => w.Kind == AlertKinds.DuplicatedPasswords);
         _ = duplicate.Accounts.Should().BeEquivalentTo([a, b]);

         // A quiet follow-up scan must still see the same snapshot in CoreAlerts.
         _ = UnitTestsHelper.WaitForAlerts(database, database.RefreshAlerts);
         _ = database.CoreAlerts[AlertKinds.DuplicatedPasswords]
            .OfType<IAccountsAlert>()
            .Single()
            .Accounts.Should().BeEquivalentTo([a, b]);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Local kinds publish on the first CoreAlertsScanCompleted before a
       * blocked leak check finishes; leaks arrive on a later completion.
      */
      public void Case11_LocalAlertsPublishBeforeLeakPhaseCompletes()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         FakePasswordFactory factory = new()
         {
            LeakGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
         };
         factory.MarkLeaked("pwned-password");

         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            factory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         database.User!.Settings.AlertsToNotify = new AlertKindList(
         [
            AlertKinds.DuplicatedPasswords,
            AlertKinds.PasswordLeaked,
         ]);

         IService service = database.User.AddService("TwoPhase");
         IAccount a = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "pwned-password");
         IAccount b = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "pwned-password");
         a.Options = AccountOption.WarnIfDuplicatedPassword | AccountOption.WarnIfPasswordLeaked;
         b.Options = AccountOption.WarnIfDuplicatedPassword | AccountOption.WarnIfPasswordLeaked;

         TaskCompletionSource localDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
         void OnLocalScan(object? sender, EventArgs e)
         {
            if (database.CoreAlerts.TryGetValue(AlertKinds.DuplicatedPasswords, out IReadOnlyList<IAlert>? dups)
               && dups.Count > 0)
            {
               _ = localDone.TrySetResult();
            }
         }

         database.CoreAlertsScanCompleted += OnLocalScan;
         try
         {
            database.RefreshAlerts();

            _ = localDone.Task.Wait(TimeSpan.FromSeconds(15))
               .Should().BeTrue("local phase should complete without waiting on leak I/O");

            _ = database.CoreAlerts[AlertKinds.DuplicatedPasswords].Should().NotBeEmpty();
            // The scan run at creation (no account, passkeys checked offline
            // only) may already have published an empty leak entry.
            _ = database.CoreAlerts.GetValueOrDefault(AlertKinds.PasswordLeaked, Array.Empty<IAlert>())
               .Should().BeEmpty();

            IAlert[] leaked = UnitTestsHelper.WaitForAlertKind(
               database,
               AlertKinds.PasswordLeaked,
               () => factory.LeakGate!.TrySetResult(true));

            _ = leaked.OfType<IAccountsAlert>().Single().Accounts.Should().BeEquivalentTo([a, b]);
         }
         finally
         {
            database.CoreAlertsScanCompleted -= OnLocalScan;
            _ = factory.LeakGate!.TrySetResult(true);
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A non-NullValueException during the leak phase must not prevent the
       * local phase from publishing, and CoreAlertsScanCompleted must still fire.
      */
      public void Case12_LeakPhaseException_StillPublishesLocalAlertsAndCompletes()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         FakePasswordFactory factory = new() { ThrowOnLeakCheck = true };

         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            factory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.DuplicatedPasswords]);

         IService service = database.User.AddService("ThrowService");
         IAccount a = service.AddAccount("A", UnitTestsHelper.Ids("a@test"), "shared-secret");
         IAccount b = service.AddAccount("B", UnitTestsHelper.Ids("b@test"), "shared-secret");
         a.Options = AccountOption.WarnIfDuplicatedPassword | AccountOption.WarnIfPasswordLeaked;
         b.Options = AccountOption.WarnIfDuplicatedPassword | AccountOption.WarnIfPasswordLeaked;

         int completions = 0;
         void OnCompleted(object? sender, EventArgs e) => Interlocked.Increment(ref completions);
         database.CoreAlertsScanCompleted += OnCompleted;

         try
         {
            IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(
               database,
               AlertKinds.DuplicatedPasswords,
               database.RefreshAlerts);

            _ = alerts.OfType<IAccountsAlert>().Single().Accounts.Should().BeEquivalentTo([a, b]);
            _ = completions.Should().BeGreaterThan(0);
         }
         finally
         {
            database.CoreAlertsScanCompleted -= OnCompleted;
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A scan is background work, not user activity: reading the passkeys for
       * the passkey alerts must not restart the idle countdown.
      */
      public void Case13_AlertScan_DoesNotResetTheIdleCountdown()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         database.User!.Settings.LogoutTimeout = 5;

         // With Core's 1 s tick stopped, only a vault read can move the value.
         User user = (User)database.User;
         user.StopTimer();
         user.SessionLeftTime = 120;

         _ = UnitTestsHelper.WaitForAlerts(database, database.RefreshAlerts);

         _ = user.SessionLeftTime.Should().Be(120, "a scan reads the passkeys in the background, which is not user activity");

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A leaked passkey is found by the offline filter, and no passkey is ever
       * checked online: its hash prefix would narrow the passkey search for
       * whoever holds the vault file. Account passwords still are.
      */
      public void Case14_PasskeyLeaked_CheckedOfflineOnly()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(3);
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         FakePasswordFactory factory = new() { HasLocalFilter = true };
         factory.MarkLeaked(passkeys[1]);

         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            factory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.PasskeyLeaked, AlertKinds.PasswordLeaked]);
         IAccount account = database.User.AddService("OnlineService")
            .AddAccount("Account", UnitTestsHelper.Ids("account@test"), "account-password");
         account.Options = AccountOption.WarnIfPasswordLeaked;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.PasskeyLeaked, database.RefreshAlerts);

         _ = alerts.OfType<IPasskeyLeakedAlert>().Single().PasskeyIndexes.Should().Equal(1);
         _ = factory.OnlineChecks.Should().Contain("account-password");
         _ = factory.OnlineChecks.Should().NotContain(passkeys);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Without an offline filter, no passkey is checked at all: no alert, and
       * nothing sent online in its place.
      */
      public void Case15_PasskeyLeaked_NoOfflineFilter_NotChecked()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         FakePasswordFactory factory = new() { HasLocalFilter = false };
         factory.MarkLeaked(passkeys[0]);

         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            factory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.PasskeyLeaked]);

         IAlert[] alerts = UnitTestsHelper.WaitForAlerts(database, database.RefreshAlerts);

         _ = alerts.OfType<IPasskeyLeakedAlert>().Should().BeEmpty();
         _ = factory.OnlineChecks.Should().NotContain(passkeys);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An account password that is also a master passkey is checked offline,
       * like the passkey: a hit still flags the account, and the password is
       * never sent online.
      */
      public void Case16_PasswordLeaked_PasskeyReusedAsPassword_CheckedOfflineOnly()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         FakePasswordFactory factory = new() { HasLocalFilter = true };
         factory.MarkLeaked(passkeys[0]);

         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            factory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         database.User!.Settings.AlertsToNotify = new AlertKindList([AlertKinds.PasswordLeaked]);
         IAccount reused = database.User.AddService("ReuseService")
            .AddAccount("Reused", UnitTestsHelper.Ids("reused@test"), passkeys[0]);
         reused.Options = AccountOption.WarnIfPasswordLeaked;

         IAlert[] alerts = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.PasswordLeaked, database.RefreshAlerts);

         _ = alerts.OfType<IAccountsAlert>().Single().Accounts.Should().Equal(reused);
         _ = ((Account)reused).PasswordLeaked.Should().BeTrue();
         _ = factory.OnlineChecks.Should().NotContain(passkeys);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }
   }
}
