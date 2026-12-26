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
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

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
      /*
       * Focus and Logout are left to the host; the other window commands run in
       * the view model (see Case06 and Case15 to Case21).
      */
      public void Case01_SimpleCommands_RaiseTheirEvents()
      {
         using UserServicesViewModel vm = new("Test");
         List<string> raised = [];
         vm.FocusFilterRequested += (_, _) => raised.Add("focus");
         vm.LogoutRequested += (_, _) => raised.Add("logout");

         vm.FocusFilterCommand.Execute(null);
         vm.LogoutCommand.Execute(null);

         _ = raised.Should().Equal("focus", "logout");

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
      /*
       * The generator opens without a selection too (it copies the password it
       * shows), and writes nothing then. With a selection, the inserted password
       * goes into the account selected when it opened; a cancelled generator
       * writes nothing, and nor does one whose account was deleted, or whose
       * vault view closed (the session ended), meanwhile.
      */
      public async Task Case06_GeneratePasswordIntoSelection_WritesIntoTheAccountSelectedAtOpening()
      {
         IService service = _database!.User!.AddService("Generated");
         IAccount account = service.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "initial");
         IAccount other = service.AddAccount("Other", UnitTestsHelper.Ids("other@example.com"), "other");
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ViewResults[typeof(GeneratePasswordRequest)] = "G3nerated!Pass";

         using UserServicesViewModel vm = new("Test");

         // No selection: the generator opens, and nothing is written.
         vm.SelectedService = null;
         await ((AsyncRelayCommand)vm.GeneratePasswordCommand).ExecuteAsync(null);
         _ = dialogs.ShownRequests.Should().ContainSingle().Which.Should().BeOfType<GeneratePasswordRequest>();
         _ = account.Password.Should().Be("initial");
         _ = other.Password.Should().Be("other");

         // The account selected at opening gets the password, wherever the
         // selection is when the generator closes.
         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();
         dialogs.Showing = _ => vm.SelectedService!.SelectedAccount = vm.SelectedService.Accounts.Single(x => x.Account.ItemId == other.ItemId);
         await vm.GeneratePasswordIntoSelectionAsync();
         _ = account.Password.Should().Be("G3nerated!Pass");
         _ = other.Password.Should().Be("other");

         // A cancelled generator writes nothing.
         dialogs.Showing = null;
         _ = dialogs.ViewResults.Remove(typeof(GeneratePasswordRequest));
         await vm.GeneratePasswordIntoSelectionAsync();
         _ = dialogs.ShownRequests.Should().HaveCount(3);
         _ = other.Password.Should().Be("other");

         // Neither does one whose account was deleted while it was open.
         dialogs.ViewResults[typeof(GeneratePasswordRequest)] = "G0ne!Pass";
         dialogs.Showing = _ => service.DeleteAccount(other);
         await vm.GeneratePasswordIntoSelectionAsync();
         _ = dialogs.ShownRequests.Should().HaveCount(4);
         _ = other.Password.Should().Be("other");

         // Nor one whose vault view closed while it was open.
         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();
         dialogs.ViewResults[typeof(GeneratePasswordRequest)] = "L4te!Pass";
         dialogs.Showing = _ => vm.Dispose();
         await vm.GeneratePasswordIntoSelectionAsync();
         _ = dialogs.ShownRequests.Should().HaveCount(5);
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

      [TestMethod]
      /*
       * Ctrl+S commits the password edit in progress before saving, as a click
       * on Save does by taking the focus from the editor. Once saved, the
       * selection is restored and SelectionRestored asks the host to scroll it
       * into view, without bringing the vault forward.
      */
      public async Task Case15_Save_CommitsThePendingPasswordFirst()
      {
         IAccount account = _database!.User!.AddService("Saved").AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "initial");

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();
         FakeSecretInput input = new() { Value = "typed-before-save" };
         vm.SelectedService!.SelectedAccount!.AttachPasswordInput(input);
         List<bool> restored = [];
         vm.SelectionRestored += (_, e) => restored.Add(e.Activate);

         await ((AsyncRelayCommand)vm.SaveCommand).ExecuteAsync(null);

         _ = account.Password.Should().Be("typed-before-save");
         _ = _database.User.HasChanged().Should().BeFalse("the committed password is saved");
         _ = restored.Should().Equal(false);
         _ = vm.SelectedService!.SelectedAccount!.Account.ItemId.Should().Be(account.ItemId);
      }

      [TestMethod]
      /*
       * While the vault saves (Core writes it on a worker thread), the window
       * commands that would edit it or open a dialog do nothing: Save again,
       * the generator, Ctrl+Shift+P (its commit) and "Go to". Nor does
       * Ctrl+Shift+L: a click can move the selection then without the host
       * showing it.
      */
      public async Task Case16_WhileSaving_SaveGenerateCopyAndGoToDoNothing()
      {
         IService service = _database!.User!.AddService("Busy");
         IAccount account = service.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "initial");
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ViewResults[typeof(GeneratePasswordRequest)] = "G3nerated!Pass";

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();
         AccountViewModel selected = vm.SelectedService!.SelectedAccount!;
         selected.LoadIdentifiers();
         selected.SelectedIdentifier = selected.Identifiers[0];
         FakeSecretInput input = new() { Value = "initial" };
         selected.AttachPasswordInput(input);
         List<bool> restored = [];
         vm.SelectionRestored += (_, e) => restored.Add(e.Activate);
         int readsWhenSaving = -1;
         vm.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(vm.IsSaving) && vm.IsSaving)
            {
               input.Value = "typed-while-saving";
               readsWhenSaving = input.ReadCount;

               vm.SaveCommand.Execute(null);
               vm.GeneratePasswordCommand.Execute(null);
               vm.CopyIdentifierCommand.Execute(null);
               vm.CopyPasswordCommand.Execute(null);
               AppServices.Navigation.RequestItem(service.ItemId);
               AppServices.Navigation.RequestItem("A-unknown");
               AppServices.Navigation.RequestItem(_database.User.ItemId);
            }
         };

         await vm.SaveAsync();

         _ = readsWhenSaving.Should().Be(1, "Save itself commits once, before it starts");
         _ = input.ReadCount.Should().Be(readsWhenSaving, "nothing commits while saving");
         _ = account.Password.Should().Be("initial");
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty();
         _ = dialogs.ShownRequests.Should().BeEmpty();
         _ = dialogs.Warnings.Should().BeEmpty();
         _ = restored.Should().Equal(false);
      }

      [TestMethod]
      /*
       * "Go to" from an alert or the activity log clears the filters, selects
       * the item even when a filter hid it, and asks the host to bring the
       * vault forward (SelectionRestored with Activate).
      */
      public void Case17_GoTo_SelectsAHiddenItemAndBringsTheVaultForward()
      {
         IUser user = _database!.User!;
         IService service = user.AddService("Hidden");
         IAccount account = service.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "pw");
         _ = user.AddService("Shown");

         using UserServicesViewModel vm = new("Test");
         vm.ServiceFilter = "Shown";
         vm.RefreshFilters();
         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Shown");
         List<bool> restored = [];
         vm.SelectionRestored += (_, e) => restored.Add(e.Activate);

         AppServices.Navigation.RequestItem(account.ItemId);

         _ = restored.Should().Equal(true);
         _ = vm.ServiceFilter.Should().BeEmpty();
         _ = vm.SelectedService!.Service.ItemId.Should().Be(service.ItemId);
         _ = vm.SelectedService.SelectedAccount!.Account.ItemId.Should().Be(account.ItemId);
         _ = ViewModelTestServices.Dialogs.Warnings.Should().BeEmpty();
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * "Go to" an Id the vault does not hold brings the vault forward first,
       * so that the warning shows over it, then reports the Id.
      */
      public void Case18_GoTo_UnknownItem_WarnsOverTheVault()
      {
         using UserServicesViewModel vm = new("Test");
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         List<bool> restored = [];
         vm.SelectionRestored += (_, e) => restored.Add(e.Activate);
         int restoredWhenWarned = -1;
         dialogs.Warning = () => restoredWhenWarned = restored.Count;

         AppServices.Navigation.RequestItem("A-unknown");

         _ = restored.Should().Equal(true);
         _ = restoredWhenWarned.Should().Be(1, "the vault comes forward before the warning");
         _ = dialogs.Warnings.Should().Equal(Strings.Format(nameof(Strings.Msg_ItemNotFound), "A-unknown"));
         _ = vm.SelectedService.Should().BeNull();
      }

      [TestMethod]
      /*
       * "Go to" the user's own Id, or to no Id, opens the user settings and
       * leaves the selection as it is.
      */
      public void Case19_GoTo_OwnId_OpensTheUserSettings()
      {
         using UserServicesViewModel vm = new("Test");
         List<bool> restored = [];
         vm.SelectionRestored += (_, e) => restored.Add(e.Activate);

         AppServices.Navigation.RequestItem(_database!.User!.ItemId);
         AppServices.Navigation.RequestItem(string.Empty);

         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().Equal(new UserSettingsRequest(), new UserSettingsRequest());
         _ = ViewModelTestServices.Dialogs.Warnings.Should().BeEmpty();
         _ = restored.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A disposed vault view model no longer follows "Go to": a later request
       * selects nothing, opens nothing and reports nothing. Once the session
       * ended, "Go to" does nothing either.
      */
      public async Task Case20_GoTo_AfterDisposeOrSessionEnd_DoesNothing()
      {
         IAccount account = _database!.User!.AddService("Gone").AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "pw");
         using UserServicesViewModel vm = new("Test");

         // The constructor selects the first service: start from none.
         vm.SelectedService = null;
         vm.Dispose();
         AppServices.Navigation.RequestItem(account.ItemId);
         AppServices.Navigation.RequestItem("A-unknown");
         AppServices.Navigation.RequestItem(_database.User.ItemId);
         await vm.NavigateToAsync(account.ItemId);

         _ = vm.SelectedService.Should().BeNull();

         using UserServicesViewModel ended = new("Test");
         AppServices.Session.EndSession();
         await ended.NavigateToAsync("A-unknown");
         await ended.NavigateToAsync(string.Empty);

         _ = ViewModelTestServices.Dialogs.Warnings.Should().BeEmpty();
         _ = ViewModelTestServices.Dialogs.ShownRequests.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A failed save is shown to the user, and still ends IsSaving and restores
       * the selection, so that the host shows it again. Here Core fails because
       * the session ends as the save starts: the list is then rebuilt empty.
      */
      public async Task Case21_Save_WhenItFails_StillEndsAndRestoresTheSelection()
      {
         IAccount account = _database!.User!.AddService("Failed").AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "pw");

         using UserServicesViewModel vm = new("Test");
         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();
         List<bool> restored = [];
         vm.SelectionRestored += (_, e) => restored.Add(e.Activate);
         vm.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(vm.IsSaving) && vm.IsSaving)
            {
               AppServices.Session.EndSession();
            }
         };

         await vm.SaveAsync();

         _ = ViewModelTestServices.Dialogs.LastError.Should().Be(Strings.Msg_SessionEndedBeforeSave);
         _ = vm.IsSaving.Should().BeFalse();
         _ = restored.Should().Equal(false);
         _ = vm.Services.Should().BeEmpty();
         _ = vm.SelectedService.Should().BeNull();
      }

      [TestMethod]
      /*
       * After an undo, the host shows the selected account again and rebuilds its
       * identifier rows. With several identifiers too, this edits nothing: Redo
       * stays available, up to the last step undone.
      */
      public async Task Case22_UndoThenRedo_WhenTheAccountIsShownAgainEachTime()
      {
         IService service = _database!.User!.AddService("Reorder");
         string firstId = service.AddAccount("First", UnitTestsHelper.Ids("first@test", "first"), "pw-1").ItemId;
         _ = service.AddAccount("Second", UnitTestsHelper.Ids("second@test", "second"), "pw-2");
         _database.Save();
         _database.EditHistory.Clear();
         ViewModelTestServices.Dialogs.ViewResults[typeof(InsertIdentifierRequest)] = UnitTestsHelper.Id("third@test");

         using UserServicesViewModel vm = new("Test");
         vm.FiltersRefreshed += (_, _) => vm.SelectedService?.SelectedAccount?.LoadIdentifiers();
         _ = vm.TrySelectItem(firstId).Should().BeTrue();
         ServiceViewModel shown = vm.SelectedService!;
         List<string[]> orders = [accountIds()];

         shown.MoveAccountDownCommand.Execute(null);
         orders.Add(accountIds());
         await ((AsyncRelayCommand)shown.AddAccountCommand).ExecuteAsync(null);
         orders.Add(accountIds());
         shown.MoveAccountUpCommand.Execute(null);
         orders.Add(accountIds());

         for (int i = 2; i >= 0; i--)
         {
            vm.UndoCommand.Execute(null);
            _ = accountIds().Should().Equal(orders[i]);
            _ = vm.RedoCommand.CanExecute(null).Should().BeTrue();
         }

         for (int i = 1; i <= 3; i++)
         {
            vm.RedoCommand.Execute(null);
            _ = accountIds().Should().Equal(orders[i]);
            _ = vm.RedoCommand.CanExecute(null).Should().Be(i < 3);
         }

         string[] accountIds() => [.. service.Accounts.Select(x => x.ItemId)];
      }

      [TestMethod]
      /*
       * Undo and Redo select the account or the service that they bring back, and ask the
       * host to scroll it into view. The selection stays where it is when nothing comes
       * back, and when a filter hides what does.
      */
      public async Task Case23_UndoAndRedo_SelectWhatTheyBringBack()
      {
         IService mail = _database!.User!.AddService("Mail");
         string mainId = mail.AddAccount("Main", UnitTestsHelper.Ids("main@test"), "pw-1").ItemId;
         string oldId = mail.AddAccount("Old", UnitTestsHelper.Ids("old@test"), "pw-2").ItemId;
         string shopId = _database.User.AddService("Shop").AddAccount("Buyer", UnitTestsHelper.Ids("buyer@test"), "pw-3").ItemId;
         ViewModelTestServices.Dialogs.ViewResults[typeof(InsertIdentifierRequest)] = UnitTestsHelper.Id("added@test");
         using UserServicesViewModel vm = new("Test");
         List<bool> restored = [];
         vm.SelectionRestored += (_, e) => restored.Add(e.Activate);

         // A deleted account.
         _ = vm.TrySelectItem(oldId).Should().BeTrue();
         _ = vm.SelectedService!.DeleteAccount(vm.SelectedService.SelectedAccount!);
         _ = vm.TrySelectItem(shopId).Should().BeTrue();
         vm.UndoCommand.Execute(null);
         _ = selection().Should().Be(("Mail", oldId));

         // An addition, undone then made again.
         await ((AsyncRelayCommand)vm.SelectedService!.AddAccountCommand).ExecuteAsync(null);
         string addedId = selection().AccountId!;
         _ = addedId.Should().NotBe(oldId);
         vm.UndoCommand.Execute(null);
         _ = selection().Should().Be(("Mail", mainId));
         vm.RedoCommand.Execute(null);
         _ = selection().Should().Be(("Mail", addedId));

         // A deleted service.
         _ = vm.DeleteService(vm.Services.Single(x => x.ServiceName == "Shop"));
         vm.UndoCommand.Execute(null);
         _ = selection().Should().Be(("Shop", shopId));
         _ = restored.Should().Equal(false, false, false);

         // Nothing comes back: an edit undone in another service.
         mail.Notes = "edited";
         vm.UndoCommand.Execute(null);
         _ = selection().Should().Be(("Shop", shopId));

         // What comes back is hidden: a service, then an account of the service shown.
         _ = vm.TrySelectItem(mainId).Should().BeTrue();
         _ = vm.DeleteService(vm.Services.Single(x => x.ServiceName == "Shop"));
         vm.ServiceFilter = "Mail";
         vm.UndoCommand.Execute(null);
         _ = _database.User.Services.Should().HaveCount(2);
         _ = selection().Should().Be(("Mail", mainId));

         _ = vm.SelectedService!.DeleteAccount(vm.SelectedService.Accounts.Single(x => x.Account.ItemId == oldId));
         vm.IdentifierFilter = "main@test";
         vm.UndoCommand.Execute(null);
         _ = mail.Accounts.Should().Contain(x => x.ItemId == oldId);
         _ = selection().Should().Be(("Mail", mainId));
         _ = restored.Should().HaveCount(3);

         (string? Service, string? AccountId) selection()
            => (vm.SelectedService?.ServiceName, vm.SelectedService?.SelectedAccount?.Account.ItemId);
      }

      [TestMethod]
      [DataRow("replaced")]
      [DataRow("disk")]
      [DataRow("full")]
      /*
       * A save that fails is told with what the user can do about it: another program put
       * its own file there, the disk refuses, or the vault is full and a shorter activity
       * log makes room. The vault stays open with its changes, and can be saved again.
      */
      public async Task Case24_Save_WhenItFails_TellsWhatToDo(string cause)
      {
         HookSerializationCenter serialization = new();
         AppServices.Session.EndSession();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         string file = UnitTestsHelper.ComputeDatabaseFilePath(TestUsername);
         _database = Database.Create(
            UnitTestsHelper.CryptographyCenter,
            serialization,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            file,
            TestUsername,
            UnitTestsHelper.GetRandomStringArray(1));
         AppServices.Session.StartSession(_database);
         _ = _database.User!.AddService("Unsaved");
         DateTime ours = DateTime.MinValue;
         serialization.Serializing = value =>
         {
            if (value is not User)
            {
               return;
            }

            switch (cause)
            {
               case "replaced":
                  ours = File.GetLastWriteTimeUtc(file);
                  File.SetLastWriteTimeUtc(file, ours.AddMinutes(-5));
                  break;
               case "full":
                  throw new VaultFullException();
               default:
                  throw new IOException("disk");
            }
         };
         using UserServicesViewModel vm = new("Test");

         await vm.SaveAsync();

         _ = ViewModelTestServices.Dialogs.LastError.Should().Be(cause switch
         {
            "replaced" => Strings.Msg_VaultReplacedExternally,
            "full" => Strings.Format(nameof(Strings.Msg_SaveFailed), Strings.Error_VaultFull),
            _ => Strings.Format(nameof(Strings.Msg_SaveFailed), Strings.Error_FileAccess),
         });
         _ = vm.IsSaving.Should().BeFalse();
         _ = _database.User.HasChanged().Should().BeTrue();

         serialization.Serializing = null;
         if (cause == "replaced")
         {
            File.SetLastWriteTimeUtc(file, ours);
         }

         await vm.SaveAsync();
         _ = _database.User.HasChanged().Should().BeFalse();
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
