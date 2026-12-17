using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Activities;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Security-settings and passkey-quality alert windows fed by real Core alerts.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class IssueAlertWindowsTests
   {
      private const string TestUsername = nameof(IssueAlertWindowsTests);

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         AppServices.Settings = new InMemorySettingsStore();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
      }

      [TestCleanup]
      public void Cleanup()
      {
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
      }

      [TestMethod]
      public void Case01_SecuritySettings_ListsEveryVaultAndHostIssue()
      {
         AppServices.Settings!.Current.LoginIdleTimeoutSeconds = 0;

         IDatabase database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TestUsername);
         IUser user = database.User!;
         user.Settings.AlertsToNotify = new AlertKindList([AlertKinds.VaultSecuritySettings, AlertKinds.HostSecuritySettings]);
         user.Settings.LogoutTimeout = 0;
         user.Settings.CleaningClipboardTimeout = 0;
         user.Settings.ShowPasswordDelay = 0;
         IAccount account = user.AddService("Svc").AddAccount("Acc", UnitTestsHelper.Ids("acc@test"), "pw");
         account.Options = AccountOption.None;
         account.PasswordUpdateReminderDelay = 0;

         AppServices.Session.StartSession(database);
         _ = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.VaultSecuritySettings, database.RefreshAlerts);
         AppServices.Session.Alerts.RefreshHostAlerts();

         using SecuritySettingsAlertViewModel vm = new();
         int closed = 0;
         vm.CloseRequested += (_, _) => closed++;

         _ = vm.Issues.Select(i => i.Title).Should().Contain(
         [
            Strings.Label_SecuritySettings_AutoLogoutDisabled,
            Strings.Label_SecuritySettings_ClipboardCleaningDisabled,
            Strings.Label_SecuritySettings_QrAutoCloseDisabled,
            Strings.Label_SecuritySettings_NoAccountLeakCheck,
            Strings.Label_SecuritySettings_NoAccountDuplicateCheck,
            Strings.Label_SecuritySettings_NoAccountWeakPasswordCheck,
            Strings.Label_SecuritySettings_NoAccountUpdateReminder,
            Strings.Label_SecuritySettings_IdleLoginDisabled,
         ]);

         // A broker change reloads the list through the UI dispatcher.
         List<string> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
         AppServices.Session.Alerts.RefreshHostAlerts();
         _ = changed.Should().Contain(nameof(vm.Issues));

         vm.OkCommand.Execute(null);
         _ = closed.Should().Be(1);
      }

      [TestMethod]
      public async Task Case02_PasskeyQuality_ListsInsufficientWeakLeakedAndReusedPasskeys()
      {
         string passkey = "pk" + Guid.NewGuid().ToString("N")[..4];
         _ = UnitTestsHelper.FastPasswordFactory.GetType().GetMethod("MarkLeaked")!
            .Invoke(UnitTestsHelper.FastPasswordFactory, [passkey]);

         IDatabase database = UnitTestsHelper.CreateTestDatabase([passkey], TestUsername);
         IUser user = database.User!;
         user.Settings.AlertsToNotify = new AlertKindList(
         [
            AlertKinds.InsufficientPasskeys,
            AlertKinds.WeakPasskey,
            AlertKinds.PasskeyLeaked,
            AlertKinds.PasskeyReusedAsAccountPassword,
         ]);
         _ = user.AddService("Reuse").AddAccount("Acc", UnitTestsHelper.Ids("reuse@test"), passkey);

         AppServices.Session.StartSession(database);
         _ = UnitTestsHelper.WaitForAlertKind(database, AlertKinds.PasskeyReusedAsAccountPassword, database.RefreshAlerts);

         using PasskeyQualityAlertViewModel vm = new();
         List<string> events = [];
         ViewModelTestServices.Dialogs.Showing = request => events.Add(request.GetType().Name);
         vm.CloseRequested += (_, _) => events.Add("close");

         _ = vm.Issues.Select(i => i.Title).Should().Contain(
         [
            Strings.Label_NotifyInsufficientPasskeys,
            Strings.Label_NotifyWeakPasskey,
            Strings.Label_NotifyPasskeyReusedAsAccountPassword,
         ]);

         List<string> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
         AppServices.Session.Alerts.RefreshHostAlerts();
         _ = changed.Should().Contain(nameof(vm.Issues));

         await ((AsyncRelayCommand)vm.OpenUserSettingsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.OpenAppSettingsCommand).ExecuteAsync(null);
         vm.OkCommand.Execute(null);
         _ = events.Should().Equal(nameof(UserSettingsRequest), "close", nameof(AppSettingsRequest), "close", "close");

         // The same reuse alert feeds the account-passwords window.
         AccountPasswordsAlertViewModel accounts = new();
         _ = accounts.Alerts.Should().ContainSingle();
         AccountPasswordAlertViewModel alert = accounts.Alerts[0];
         _ = alert.Kind.Should().Be(AlertKinds.PasskeyReusedAsAccountPassword);
         _ = alert.ServiceString.Should().Be("Reuse");
         _ = alert.ReadableAlertKind.Should().NotBeNullOrEmpty();
         _ = alert.AccountString.Should().NotBeNull();

         accounts.Text = "no-such-account";
         _ = accounts.Alerts.Should().BeEmpty();
         accounts.Text = "reuse";
         _ = accounts.Alerts.Should().ContainSingle();

         accounts.Kind = AlertKinds.PasswordLeaked;
         _ = accounts.Alerts.Should().BeEmpty();
         accounts.ReadableAlertKind = accounts.KindOptions[^1];
         _ = accounts.Kind.Should().Be(AlertKinds.PasskeyReusedAsAccountPassword);
         _ = accounts.Alerts.Should().ContainSingle();

         accounts.ClearFiltersCommand.Execute(null);
         _ = accounts.Kind.Should().Be(EnumHelper.AccountPasswordFilterAll);
         _ = accounts.Text.Should().BeEmpty();

         string? requested = null;
         AppServices.Navigation.ItemRequested += (_, e) => requested = e.ItemId;
         accounts.Alerts[0].GoToCommand.Execute(null);
         _ = requested.Should().Be(accounts.Alerts[0].Account.ItemId);
      }

      [TestMethod]
      public void Case03_UserActivities_FilterTheSessionActivities()
      {
         IDatabase database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TestUsername);
         AppServices.Session.StartSession(database);
         _ = database.Activities.Should().NotBeNullOrEmpty();

         UserActivitiesViewModel vm = new();
         int total = vm.Activities.Count;
         _ = total.Should().BeGreaterThan(0);
         _ = vm.FiltersHeader.Should().Contain(total.ToString(System.Globalization.CultureInfo.CurrentCulture));

         vm.SearchCriteria = "no-such-activity-text";
         _ = vm.Activities.Should().BeEmpty();
         vm.SearchCriteria = string.Empty;

         vm.ToDateFilter = DateTime.Now.Date.AddDays(-1);
         _ = vm.Activities.Should().BeEmpty("every activity happened today, after the to-date");
         vm.FromDateFilter = DateTime.Now.Date.AddDays(-2);
         vm.NeedsReview = true;
         vm.EventType = ActivityEventType.DatabaseSaved;

         vm.ClearFiltersCommand.Execute(null);
         _ = vm.Activities.Should().HaveCount(total);

         foreach (string option in vm.SortOptions)
         {
            vm.SelectedSortOption = option;
            _ = vm.Activities.Should().HaveCount(total);
         }
      }

      private sealed class InMemorySettingsStore : IAppSettingsStore
      {
         public AppSettings Current { get; set; } = new() { DefaultDatabaseDirectory = Path.GetTempPath() };

         public string ConfigFilePath => "config.json";

         public bool Load() => true;

         public void Save()
         {
         }

         public AppSettings CreateDefault() => new() { DefaultDatabaseDirectory = Path.GetTempPath() };
      }
   }
}
