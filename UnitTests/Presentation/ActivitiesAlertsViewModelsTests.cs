using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Activities;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class ActivitiesAlertsViewModelsTests
   {
      [TestCleanup]
      public void Cleanup() => AppServices.Reset();

      [TestMethod]
      public void Activity_MeetsConditions_AppliesDateTypeReviewAndSearch()
      {
         DateTime today = DateTime.Now.Date;
         ActivityViewModel vm = new(new FakeActivity(today.AddDays(-2), "item-1", ActivityEventType.DatabaseOpened, needsReview: false));
         DateTime noFilter = today.AddDays(1);

         vm.MeetsConditions(noFilter, noFilter, ActivityEventType.None, string.Empty, needsReview: false).Should().BeTrue();
         vm.MeetsConditions(today.AddDays(-1), noFilter, ActivityEventType.None, string.Empty, false).Should().BeFalse();
         vm.MeetsConditions(noFilter, today.AddDays(-3), ActivityEventType.None, string.Empty, false).Should().BeFalse();
         vm.MeetsConditions(noFilter, noFilter, ActivityEventType.DatabaseSaved, string.Empty, false).Should().BeFalse();
         vm.MeetsConditions(noFilter, noFilter, ActivityEventType.None, string.Empty, needsReview: true).Should().BeFalse();
         vm.MeetsConditions(noFilter, noFilter, ActivityEventType.None, "item-1", false).Should().BeTrue();
         vm.MeetsConditions(noFilter, noFilter, ActivityEventType.None, "no-such-text", false).Should().BeFalse();
      }

      [TestMethod]
      public void Activity_NeedsReviewSetter_WritesThrough()
      {
         FakeActivity activity = new(DateTime.Now, "id", ActivityEventType.DatabaseOpened, needsReview: true);
         ActivityViewModel vm = new(activity);

         vm.NeedsReview = false;

         activity.NeedsReview.Should().BeFalse();
         vm.NeedsReviewString.Should().Be(Strings.Label_Reviewed);
      }

      [TestMethod]
      /*
       * A message can quote identifiers: like them, its copy is cleared after the
       * vault's delay, and nothing is copied once the vault is closed.
      */
      public void Activity_Copy_IsClearedAfterTheVaultsDelay()
      {
         const string username = nameof(Activity_Copy_IsClearedAfterTheVaultsDelay);
         ViewModelTestServices.Install();
         UnitTestsHelper.ClearTestEnvironment(username);
         try
         {
            IDatabase database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), username);
            database.User!.Settings.CleaningClipboardTimeout = 17;
            AppServices.Session.StartSession(database);
            ActivityViewModel vm = new(new FakeActivity(DateTime.Now, "id", ActivityEventType.DatabaseOpened, needsReview: false));

            vm.CopyCommand.Execute(null);

            ViewModelTestServices.Clipboard.Texts.Should().Equal(vm.Message);
            ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(17));

            AppServices.Session.EndSession();
            vm.CopyCommand.Execute(null);

            ViewModelTestServices.Clipboard.Texts.Should().ContainSingle();
         }
         finally
         {
            ViewModelTestServices.Reset();
            UnitTestsHelper.ClearTestEnvironment(username);
         }
      }

      [TestMethod]
      public void UserActivities_WithoutDatabase_IsEmpty_AndOptionsRoundTrip()
      {
         UserActivitiesViewModel vm = new();

         vm.Activities.Should().BeEmpty();
         vm.EventTypeOptions.Should().HaveCount(Enum.GetValues<ActivityEventType>().Length);
         vm.EventTypeOptions[0].Should().Be(Strings.Filter_All);

         vm.ReadableEventType = ActivityEventType.LoginFailed.ToReadableString();
         vm.EventType.Should().Be(ActivityEventType.LoginFailed);

         vm.NeedsReview = true;
         vm.ClearFilters();
         vm.EventType.Should().Be(ActivityEventType.None);
         vm.NeedsReview.Should().BeFalse();
      }

      [TestMethod]
      public void UserActivities_SortOptions_RoundTripThroughSelectedSortOption()
      {
         UserActivitiesViewModel vm = new();

         vm.SortOrder.Should().Be(ActivitySortOrder.NewestFirst);
         vm.SortOptions.Should().HaveCount(Enum.GetValues<ActivitySortOrder>().Length);
         foreach (ActivitySortOrder order in Enum.GetValues<ActivitySortOrder>())
         {
            vm.SelectedSortOption = vm.SortOptions[(int)order];
            vm.SortOrder.Should().Be(order);
            vm.SelectedSortOption.Should().Be(vm.SortOptions[(int)order]);
         }

         vm.SelectedSortOption = "not an option";
         vm.SortOrder.Should().Be(ActivitySortOrder.Message);
      }

      [TestMethod]
      public void ActivitySort_UsesTheTimestamp_NotTheLocalizedDateText()
      {
         _ = LocalizationService.Apply("fr");
         try
         {
            ActivityViewModel older = new(new FakeActivity(new DateTime(2026, 1, 20, 9, 0, 0), "a", ActivityEventType.DatabaseOpened, needsReview: true));
            ActivityViewModel newer = new(new FakeActivity(new DateTime(2026, 2, 3, 9, 0, 0), "b", ActivityEventType.LoginFailed, needsReview: false));
            ActivityViewModel[] activities = [older, newer];

            UserActivitiesViewModel.Sort(activities, ActivitySortOrder.NewestFirst).Should().Equal(newer, older);
            UserActivitiesViewModel.Sort(activities, ActivitySortOrder.OldestFirst).Should().Equal(older, newer);
            UserActivitiesViewModel.Sort(activities, ActivitySortOrder.NeedsReviewFirst).Should().Equal(older, newer);
            UserActivitiesViewModel.Sort(activities, ActivitySortOrder.EventType)
               .Should().BeInAscendingOrder(x => x.EventType, StringComparer.CurrentCulture);
            UserActivitiesViewModel.Sort(activities, ActivitySortOrder.Message)
               .Should().BeInAscendingOrder(x => x.Message, StringComparer.CurrentCulture);
         }
         finally
         {
            _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         }
      }

      [TestMethod]
      public void AccountPasswordsAlert_KindOptions_RoundTripThroughReadableKind()
      {
         AccountPasswordsAlertViewModel vm = new();

         vm.KindOptions.Should().HaveCount(5);
         foreach (string option in vm.KindOptions)
         {
            vm.ReadableAlertKind = option;
            vm.ReadableAlertKind.Should().Be(option);
         }

         vm.ClearFilters();
         vm.Kind.Should().Be(EnumHelper.AccountPasswordFilterAll);
         vm.Alerts.Should().BeEmpty();
      }

      [TestMethod]
      public void AccountPasswordKindFilter_AllCoversOnlyAccountPasswordKinds()
      {
         EnumHelper.MatchesAccountPasswordKindFilter(AlertKinds.PasswordLeaked, EnumHelper.AccountPasswordFilterAll).Should().BeTrue();
         EnumHelper.MatchesAccountPasswordKindFilter(AlertKinds.DuplicatedPasswords, EnumHelper.AccountPasswordFilterAll).Should().BeFalse();
         EnumHelper.MatchesAccountPasswordKindFilter(AlertKinds.WeakAccountPassword, AlertKinds.PasswordLeaked).Should().BeFalse();
      }

      [TestMethod]
      public async Task IssueAlerts_WithoutAlerts_AreEmpty_AndCloseOnceTheSettingsTheyOpenAreClosed()
      {
         FakeDialogService dialogs = new();
         AppServices.Dialogs = dialogs;
         using SecuritySettingsAlertViewModel vm = new();
         List<string> events = [];
         dialogs.Showing = request => events.Add(request.GetType().Name);
         vm.CloseRequested += (s, e) => events.Add("close");

         vm.Issues.Should().BeEmpty();
         await ((AsyncRelayCommand)vm.OpenAppSettingsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.OpenUserSettingsCommand).ExecuteAsync(null);

         events.Should().Equal(nameof(AppSettingsRequest), "close", nameof(UserSettingsRequest), "close");
      }

      private sealed class FakeActivity(DateTime dateTime, string itemId, ActivityEventType eventType, bool needsReview) : IActivity
      {
         public DateTime DateTime { get; } = dateTime;
         public string ItemId { get; } = itemId;
         public string? Username => "alice";
         public string? ServiceName => null;
         public string? AccountName => null;
         public string? FieldName => null;
         public string? FieldValue => null;
         public string? ParentName => null;
         public ActivityEventType EventType { get; } = eventType;
         public bool NeedsReview { get; set; } = needsReview;
      }
   }
}
