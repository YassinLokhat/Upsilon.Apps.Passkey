using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Commands, events, debounced filters, save and title refresh of <see cref="UserServicesViewModel"/>.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class UserServicesCommandsTests
   {
      private const string TestUsername = nameof(UserServicesCommandsTests);

      private IDatabase? _database;
      private string[] _passkeys = [];

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         _passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _database = UnitTestsHelper.CreateTestDatabase(_passkeys, TestUsername);
         AppServices.Session.StartSession(_database);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _database = null;
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
      }

      private static FakeTimerFactory _timers => (FakeTimerFactory)AppServices.Timers!;

      [TestMethod]
      public void Case01_SimpleCommands_RaiseTheirEvents()
      {
         using UserServicesViewModel vm = new("Test");
         List<string> raised = [];
         vm.SaveRequested += (_, _) => raised.Add("save");
         vm.GeneratePasswordRequested += (_, _) => raised.Add("generate");
         vm.FocusFilterRequested += (_, _) => raised.Add("focus");
         vm.CopyIdentifierRequested += (_, _) => raised.Add("identifier");
         vm.CopyPasswordRequested += (_, _) => raised.Add("password");
         vm.LogoutRequested += (_, _) => raised.Add("logout");

         vm.SaveCommand.Execute(null);
         vm.GeneratePasswordCommand.Execute(null);
         vm.FocusFilterCommand.Execute(null);
         vm.CopyIdentifierCommand.Execute(null);
         vm.CopyPasswordCommand.Execute(null);
         vm.LogoutCommand.Execute(null);

         _ = raised.Should().Equal("save", "generate", "focus", "identifier", "password", "logout");

         vm.ServiceFilter = "x";
         vm.ClearFiltersCommand.Execute(null);
         _ = vm.ServiceFilter.Should().BeEmpty();
      }

      [TestMethod]
      public async Task Case02_DialogCommands_ShowTheExpectedRequests()
      {
         using UserServicesViewModel vm = new("Test");
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;

         await ((AsyncRelayCommand)vm.ShowActivitiesCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.ShowActivityAlertsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.ShowDuplicatedPasswordAlertsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.ShowExpiredPasswordAlertsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.ShowLeakedPasswordAlertsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.ShowWeakPasswordAlertsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.ShowSecuritySettingsAlertsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.ShowPasskeyQualityAlertsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.UserSettingsCommand).ExecuteAsync(null);
         await ((AsyncRelayCommand)vm.AppSettingsCommand).ExecuteAsync(null);

         _ = dialogs.ShownRequests.Should().HaveCount(10);
         _ = dialogs.ShownRequests[0].Should().Be(new ActivitiesRequest(NeedsReview: false));
         _ = dialogs.ShownRequests[1].Should().Be(new ActivitiesRequest(NeedsReview: true));
         _ = dialogs.ShownRequests[2].Should().BeOfType<DuplicatedPasswordsAlertRequest>();
         _ = dialogs.ShownRequests[3].Should().Be(new AccountPasswordsAlertRequest(AlertKinds.PasswordUpdateReminder));
         _ = dialogs.ShownRequests[4].Should().Be(new AccountPasswordsAlertRequest(AlertKinds.PasswordLeaked));
         _ = dialogs.ShownRequests[5].Should().Be(new AccountPasswordsAlertRequest(AlertKinds.WeakAccountPassword));
         _ = dialogs.ShownRequests[6].Should().BeOfType<SecuritySettingsAlertRequest>();
         _ = dialogs.ShownRequests[7].Should().BeOfType<PasskeyQualityAlertRequest>();
         _ = dialogs.ShownRequests[8].Should().BeOfType<UserSettingsRequest>();
         _ = dialogs.ShownRequests[9].Should().BeOfType<AppSettingsRequest>();
      }

      [TestMethod]
      public void Case03_Filters_AreDebouncedThroughTheTimer()
      {
         IUser user = _database!.User!;
         IService alpha = user.AddService("Alpha");
         _ = user.AddService("Beta");
         _ = alpha.AddAccount("Account", UnitTestsHelper.Ids("alpha@example.com"), "initial");

         using UserServicesViewModel vm = new("Test");
         FakeTimer debounce = _timers.Last!;
         int refreshed = 0;
         vm.FiltersRefreshed += (_, _) => refreshed++;

         vm.ServiceFilter = "Alpha";
         _ = debounce.IsRunning.Should().BeTrue();
         _ = vm.Services.Should().HaveCount(2, "the refresh waits for the debounce tick");

         debounce.Fire();
         _ = debounce.IsRunning.Should().BeFalse();
         _ = refreshed.Should().Be(1);
         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Alpha");

         vm.ServiceFilter = string.Empty;
         vm.IdentifierFilter = "alpha@";
         vm.TextFilter = "Account";
         vm.ChangedItemsOnly = true;
         vm.ChangedItemsOnly = false;
         debounce.Fire();
         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Alpha");

         vm.SelectedTypeChoice = null!;
         _ = vm.Type.Should().Be(IdentifierViewModel.AllIdentifierType);
         _ = vm.TypeLabel.Should().NotBeNullOrEmpty();
      }

      [TestMethod]
      public async Task Case04_SaveAsync_RestoresServiceAndAccountSelection()
      {
         IUser user = _database!.User!;
         IService service = user.AddService("Saved");
         IAccount account = service.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "initial");
         _ = service.AddAccount("Other", UnitTestsHelper.Ids("other@example.com"), "initial");

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();

         List<bool> saving = [];
         vm.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(vm.IsSaving))
            {
               saving.Add(vm.IsSaving);
            }
         };

         await vm.SaveAsync();

         _ = saving.Should().Equal(true, false);
         _ = vm.SelectedService!.Service.ItemId.Should().Be(service.ItemId);
         _ = vm.SelectedService.SelectedAccount!.Account.ItemId.Should().Be(account.ItemId);
         _ = user.HasChanged().Should().BeFalse();
      }

      [TestMethod]
      public async Task Case05_SaveAsync_DoesNothingWithoutSessionOrAfterDispose()
      {
         using UserServicesViewModel vm = new("Test");

         // Dispose is idempotent: a second call must be harmless.
         vm.Dispose();
         vm.Dispose();

         // Disposed view models ignore late refreshes.
         vm.OnLanguageChanged();
         vm.OnThemeChanged();
         vm.ApplyAlertSummary(Upsilon.Apps.Passkey.GUI.Presentation.Alerts.AlertSummary.Empty);
         _ = vm.ShowAlerts.Should().BeEmpty();

         await vm.SaveAsync();
         _ = vm.IsSaving.Should().BeFalse();

         AppServices.Session.EndSession();
         using UserServicesViewModel noSession = new("Test");
         await noSession.SaveAsync();
         _ = noSession.IsSaving.Should().BeFalse();
         _ = noSession.Services.Should().BeEmpty();
      }

      [TestMethod]
      public async Task Case06_GeneratePasswordIntoSelection_WritesDialogResult()
      {
         IUser user = _database!.User!;
         IService service = user.AddService("Generated");
         IAccount account = service.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "initial");

         using UserServicesViewModel vm = new("Test");

         // No selection: nothing to fill.
         vm.SelectedService = null;
         await vm.GeneratePasswordIntoSelectionAsync();
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().BeEmpty();

         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();

         // Cancelled generator leaves the password untouched.
         await vm.GeneratePasswordIntoSelectionAsync();
         _ = account.Password.Should().Be("initial");

         ViewModelTestServices.Dialogs.ViewResults[typeof(GeneratePasswordRequest)] = "G3nerated!Pass";
         await vm.GeneratePasswordIntoSelectionAsync();

         _ = vm.CurrentPassword.Should().Be("G3nerated!Pass");
         _ = account.Password.Should().Be("G3nerated!Pass");
      }

      [TestMethod]
      public void Case07_TitleTimer_ShowsChangesAndSessionTime()
      {
         using UserServicesViewModel vm = new("Display");
         FakeTimer titleTimer = _timers.Created[0];

         _ = titleTimer.IsRunning.Should().BeTrue();
         _ = titleTimer.Interval.Should().Be(TimeSpan.FromMilliseconds(500));

         _ = _database!.User!.AddService("Dirty");
         titleTimer.Fire();

         _ = vm.Title.Should().StartWith(Strings.Format(nameof(Strings.Title_UserServices), AppServices.Info.Title, "Display"));
         _ = vm.Title.Should().Contain(" - *");

         vm.Dispose();
         _ = titleTimer.IsDisposed.Should().BeTrue();
         _ = _timers.Created[1].IsDisposed.Should().BeTrue();
      }

      [TestMethod]
      public void Case08_ThemeAndLanguageRefresh_NotifyListeners()
      {
         _ = _database!.User!.AddService("Themed");
         using UserServicesViewModel vm = new("Test");
         List<string> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
         int theme = 0, language = 0;
         vm.ThemeRefreshed += (_, _) => theme++;
         vm.LanguageRefreshed += (_, _) => language++;

         vm.OnThemeChanged();
         vm.OnLanguageChanged();

         _ = theme.Should().Be(1);
         _ = language.Should().Be(1);
         _ = changed.Should().Contain([nameof(vm.ShowAlertsSeverity), nameof(vm.ShowPasskeyQualityAlertsSeverity), nameof(vm.TypeLabel)]);
      }

      [TestMethod]
      public void Case09_TrySelectItem_UnknownPrefixClearsSelection()
      {
         IService service = _database!.User!.AddService("Prefix");
         using UserServicesViewModel vm = new("Test");

         _ = vm.TrySelectItem(service.ItemId).Should().BeTrue();
         _ = vm.TrySelectItem("Zunknown").Should().BeFalse();
         _ = vm.SelectedService.Should().BeNull();
         _ = vm.TrySelectItem("A-missing").Should().BeFalse();
      }

      [TestMethod]
      public void Case10_UndoRedo_RestoreSelection()
      {
         IUser user = _database!.User!;
         IService service = user.AddService("History");
         IAccount account = service.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "initial");

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();

         vm.SelectedService!.SelectedAccount!.Password = "Changed!123";
         _ = vm.UndoCommand.CanExecute(null).Should().BeTrue();

         vm.UndoCommand.Execute(null);
         _ = vm.SelectedService!.Service.ItemId.Should().Be(service.ItemId);
         _ = vm.SelectedService.SelectedAccount!.Account.ItemId.Should().Be(account.ItemId);

         _ = vm.RedoCommand.CanExecute(null).Should().BeTrue();
         vm.RedoCommand.Execute(null);
         _ = account.Password.Should().Be("Changed!123");
      }

      [TestMethod]
      /*
       * Undo of an account move rebuilds the service's accounts under the same
       * ItemIds: the view models follow the new instances, so an edit made
       * afterwards reaches the vault and survives Save.
      */
      public void Case11_UndoMove_EditsReachTheRebuiltAccounts()
      {
         IService service = _database!.User!.AddService("Reorder");
         IAccount first = service.AddAccount("First", UnitTestsHelper.Ids("first@example.com"), "pw-1");
         string firstId = first.ItemId;
         string secondId = service.AddAccount("Second", UnitTestsHelper.Ids("second@example.com"), "pw-2").ItemId;

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(firstId).Should().BeTrue();
         vm.SelectedService!.MoveAccountDownCommand.Execute(null);
         _ = service.Accounts.Select(x => x.ItemId).Should().Equal(secondId, firstId);

         vm.UndoCommand.Execute(null);

         _ = service.Accounts.Select(x => x.ItemId).Should().Equal(firstId, secondId);
         _ = service.Accounts.Any(x => ReferenceEquals(x, first)).Should().BeFalse("undo rebuilds the accounts");
         ServiceViewModel serviceViewModel = vm.SelectedService!;
         _assertViewModelsFollowTheModel(serviceViewModel, service);
         _ = serviceViewModel.SelectedAccount!.Account.ItemId.Should().Be(firstId);

         serviceViewModel.SelectedAccount.Notes = "kept after undo";

         _ = service.Accounts.Single(x => x.ItemId == firstId).Notes.Should().Be("kept after undo");
         _assertSavedAndReopened(service.ItemId, [firstId, secondId], firstId, "kept after undo");
      }

      [TestMethod]
      /*
       * Redo of an account move rebuilds the accounts again: the view models
       * follow, and an edit made afterwards survives Save.
      */
      public void Case12_RedoMove_EditsReachTheRebuiltAccounts()
      {
         IService service = _database!.User!.AddService("Reorder");
         string firstId = service.AddAccount("First", UnitTestsHelper.Ids("first@example.com"), "pw-1").ItemId;
         string secondId = service.AddAccount("Second", UnitTestsHelper.Ids("second@example.com"), "pw-2").ItemId;

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(firstId).Should().BeTrue();
         vm.SelectedService!.MoveAccountDownCommand.Execute(null);
         vm.UndoCommand.Execute(null);
         IAccount[] beforeRedo = [.. service.Accounts];

         vm.RedoCommand.Execute(null);

         _ = service.Accounts.Select(x => x.ItemId).Should().Equal(secondId, firstId);
         _ = service.Accounts.Any(x => beforeRedo.Any(y => ReferenceEquals(x, y))).Should().BeFalse("redo rebuilds the accounts");
         ServiceViewModel serviceViewModel = vm.SelectedService!;
         _assertViewModelsFollowTheModel(serviceViewModel, service);
         _ = serviceViewModel.SelectedAccount!.Account.ItemId.Should().Be(firstId);

         serviceViewModel.SelectedAccount.Notes = "kept after redo";

         _ = service.Accounts.Single(x => x.ItemId == firstId).Notes.Should().Be("kept after redo");
         _assertSavedAndReopened(service.ItemId, [secondId, firstId], firstId, "kept after redo");
      }

      [TestMethod]
      /*
       * A service rebuilt under the same ItemId behind the view model (deleted
       * on the model, then restored by Undo) gets a new view model.
      */
      public void Case13_ServiceRebuiltBehindTheViewModel_GetsANewViewModel()
      {
         IUser user = _database!.User!;
         IService service = user.AddService("Restored");
         string serviceId = service.ItemId;
         _ = service.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "pw");

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(serviceId).Should().BeTrue();
         ServiceViewModel stale = vm.SelectedService!;

         user.DeleteService(service);
         vm.UndoCommand.Execute(null);

         IService restored = user.Services.Single(x => x.ItemId == serviceId);
         _ = restored.Should().NotBeSameAs(service, "undo rebuilds the service");
         _ = vm.Services.Should().NotContain(stale);
         _ = vm.SelectedService.Should().NotBeNull().And.NotBeSameAs(stale);
         _ = vm.SelectedService!.Service.Should().BeSameAs(restored);
         _assertViewModelsFollowTheModel(vm.SelectedService, restored);
      }

      [TestMethod]
      /*
       * A vault written by an earlier version can hold two accounts sharing an
       * ItemId: the view model listed the first one only. Login now gives the
       * second its own id, and both are listed.
      */
      public void Case14_AccountsSharingAnId_AreBothListedAfterLogin()
      {
         IService service = _database!.User!.AddService("Shared");
         IAccount first = service.AddAccount("First", UnitTestsHelper.Ids("first@example.com"), "pw-1");
         IAccount second = service.AddAccount("Second", UnitTestsHelper.Ids("second@example.com"), "pw-2");
         string serviceId = service.ItemId;
         ((Account)second).ItemId = first.ItemId;
         _database.Save();
         AppServices.Session.EndSession();

         _database = UnitTestsHelper.OpenTestDatabase(_passkeys, out _, username: TestUsername);
         AppServices.Session.StartSession(_database);

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(serviceId).Should().BeTrue();
         _ = vm.SelectedService!.Accounts.Select(x => x.Account.Label).Should().Equal("First", "Second");
         _ = vm.SelectedService.Accounts.Select(x => x.Account.ItemId).Should().OnlyHaveUniqueItems();
         _ = vm.SelectedService.Accounts[0].Account.ItemId.Should().Be(first.ItemId);
      }

      private static void _assertViewModelsFollowTheModel(ServiceViewModel serviceViewModel, IService service)
      {
         IAccount[] live = [.. service.Accounts];
         _ = serviceViewModel.Accounts.Should().HaveCount(live.Length);

         for (int i = 0; i < live.Length; i++)
         {
            _ = serviceViewModel.Accounts[i].Account.Should().BeSameAs(live[i]);
            _ = serviceViewModel.Holds(live[i]).Should().BeTrue();
         }

         _ = serviceViewModel.Accounts.Should().Contain(serviceViewModel.SelectedAccount!);
      }

      private void _assertSavedAndReopened(string serviceId, string[] accountIds, string editedId, string notes)
      {
         _database!.Save();
         _database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(_passkeys, out _, username: TestUsername);
         try
         {
            IService service = reopened.User!.Services.Single(x => x.ItemId == serviceId);
            _ = service.Accounts.Select(x => x.ItemId).Should().Equal(accountIds);
            _ = service.Accounts.Single(x => x.ItemId == editedId).Notes.Should().Be(notes);
         }
         finally
         {
            reopened.Close();
         }
      }
   }
}
