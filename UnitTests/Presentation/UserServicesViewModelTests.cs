using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class UserServicesViewModelTests
   {
      private const string TestUsername = nameof(UserServicesViewModelTests);

      private IDatabase? _database;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();

         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _database = UnitTestsHelper.CreateTestDatabase(passkeys, TestUsername);
         AppServices.Session.StartSession(_database);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _database = null;
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
      }

      [TestMethod]
      public void Case01_RefreshFilters_LoadsServicesFromSessionUser()
      {
         IUser user = _database!.User!;
         _ = user.AddService("Alpha Service");
         _ = user.AddService("Beta Service");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();

         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Alpha Service", "Beta Service");
      }

      [TestMethod]
      public void Case02_AddService_InsertsNewServiceAtTop()
      {
         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();

         ServiceViewModel added = vm.AddService();

         _ = added.ServiceName.Should().StartWith(Strings.Msg_NewServicePrefix);
         _ = vm.Services.Should().ContainSingle();
         _ = vm.Services[0].Should().BeSameAs(added);
         _ = _database!.User!.Services.Should().ContainSingle(s => s.ItemId == added.Service.ItemId);
      }

      [TestMethod]
      public void Case03_AddService_ReusesExistingNewServicePlaceholder()
      {
         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();

         ServiceViewModel first = vm.AddService();
         ServiceViewModel second = vm.AddService();

         _ = second.Should().BeSameAs(first);
         _ = vm.Services.Should().ContainSingle();
         _ = _database!.User!.Services.Should().ContainSingle();
      }

      [TestMethod]
      public void Case04_DeleteService_RemovesFromViewAndUser()
      {
         IService service = _database!.User!.AddService("To Delete");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();

         ServiceViewModel toDelete = vm.Services.Single();
         int nextIndex = vm.DeleteService(toDelete);

         _ = vm.Services.Should().BeEmpty();
         _ = nextIndex.Should().Be(-1);
         _ = _database.User.Services.Should().NotContain(s => s.ItemId == service.ItemId);
      }

      [TestMethod]
      public async Task Case04b_DeleteServiceCommand_AsksThroughSharedDialogs()
      {
         _ = _database!.User!.AddService("Keep On No");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();
         vm.SelectedService = vm.Services.Single();

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         await ((AsyncRelayCommand)vm.DeleteServiceCommand).ExecuteAsync(null);
         _ = vm.Services.Should().ContainSingle();

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         await ((AsyncRelayCommand)vm.DeleteServiceCommand).ExecuteAsync(null);
         _ = vm.Services.Should().BeEmpty();
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(2);
      }

      [TestMethod]
      public void Case05_RefreshFilters_AppliesServiceNameFilter()
      {
         IUser user = _database!.User!;
         _ = user.AddService("Keep Me");
         _ = user.AddService("Drop Me");

         using UserServicesViewModel vm = new("Test");
         vm.ServiceFilter = "Keep";
         vm.RefreshFilters();

         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Keep Me");
      }

      [TestMethod]
      public void Case06_RefreshFilters_ClearsWhenSessionHasNoUser()
      {
         using UserServicesViewModel vm = new("Test");
         _ = vm.AddService();
         _ = vm.Services.Should().NotBeEmpty();

         AppServices.Session.EndSession(closeDatabase: false);
         _database?.Close();
         _database = null;

         vm.RefreshFilters();

         _ = vm.Services.Should().BeEmpty();
      }

      [TestMethod]
      public void Case07_RefreshFilters_AppliesIdentifierTypeFilter()
      {
         IUser user = _database!.User!;
         IService emailService = user.AddService("Email Service");
         _ = emailService.AddAccount("Mail", [new Identifier(IdentifierType.Email, "a@test.te")]);
         IService userService = user.AddService("User Service");
         _ = userService.AddAccount("User", [new Identifier(IdentifierType.Username, "alice")]);

         using UserServicesViewModel vm = new("Test");
         vm.Type = IdentifierType.Email;
         vm.RefreshFilters();

         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Email Service");
         _ = vm.TypeChoices.Select(c => c.Display).Should().Equal(
            IdentifierViewModel.AllTypeGlyph,
            "👤", "📧", "🖁", "🗝", "📲");
      }

      [TestMethod]
      public void Case08_ClearFilters_ResetsIdentifierTypeToAll()
      {
         using UserServicesViewModel vm = new("Test");
         vm.Type = IdentifierType.Passkey;
         vm.IdentifierFilter = "x";

         vm.ClearFilters();

         _ = vm.Type.Should().Be(IdentifierViewModel.AllIdentifierType);
         _ = vm.IdentifierFilter.Should().BeEmpty();
         _ = vm.TypeLabel.Should().Be(Strings.IdentifierType_All);
      }

      [TestMethod]
      public void Case08b_SelectedTypeChoice_MirrorsTheIdentifierTypeFilter()
      {
         using UserServicesViewModel vm = new("Test");
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         _ = vm.SelectedTypeChoice.Should().BeSameAs(vm.TypeChoices[0]);
         _ = vm.SelectedTypeChoice.ToString().Should().Be(IdentifierViewModel.AllTypeGlyph);

         vm.SelectedTypeChoice = vm.TypeChoices.Single(c => c.Type == IdentifierType.Email);
         _ = vm.Type.Should().Be(IdentifierType.Email);

         vm.SelectedTypeChoice = null!;
         _ = vm.Type.Should().Be(IdentifierType.Email);

         vm.ClearFilters();
         _ = vm.SelectedTypeChoice.Should().BeSameAs(vm.TypeChoices[0]);
         _ = changed.Should().Contain(nameof(UserServicesViewModel.SelectedTypeChoice));
      }

      [TestMethod]
      public void Case09_OnLanguageChanged_RebuildsSessionLeftTimeTitle()
      {
         _database!.User!.Settings.LogoutTimeout = 5;
         ((User)_database.User).ResetTimer();

         using UserServicesViewModel vm = new("TestUser");
         LocalizationService.Apply(LocalizationService.DefaultLanguageCode, forceRefresh: true);
         vm.OnLanguageChanged();

         string englishSuffix = Strings.Format(nameof(Strings.Msg_SessionLeftTime), 5, 0);
         string englishTitle = vm.Title;
         _ = englishTitle.Should().Contain(englishSuffix);

         AppLanguage satellite = LocalizationService.Shipped.First(l =>
            !string.Equals(l.Code, LocalizationService.DefaultLanguageCode, StringComparison.OrdinalIgnoreCase));
         LocalizationService.Apply(satellite.Code, forceRefresh: true);
         vm.OnLanguageChanged();

         string localizedSuffix = Strings.Format(nameof(Strings.Msg_SessionLeftTime), 5, 0);
         _ = localizedSuffix.Should().NotBe(englishSuffix);
         _ = vm.Title.Should().Contain(localizedSuffix);
         _ = vm.Title.Should().NotBe(englishTitle);

         LocalizationService.Apply(LocalizationService.DefaultLanguageCode, forceRefresh: true);
      }

      [TestMethod]
      public void Case10_UndoRedoCommands_TrackEditHistoryCanExecute()
      {
         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();

         _ = vm.UndoCommand.CanExecute(null).Should().BeFalse();
         _ = vm.RedoCommand.CanExecute(null).Should().BeFalse();

         _ = _database!.User!.AddService("Undoable Service");

         _ = vm.UndoCommand.CanExecute(null).Should().BeTrue();
         _ = vm.RedoCommand.CanExecute(null).Should().BeFalse();

         vm.UndoCommand.Execute(null);

         _ = _database.User.Services.Should().BeEmpty();
         _ = vm.UndoCommand.CanExecute(null).Should().BeFalse();
         _ = vm.RedoCommand.CanExecute(null).Should().BeTrue();

         vm.RedoCommand.Execute(null);

         _ = _database.User.Services.Should().ContainSingle(s => s.ServiceName == "Undoable Service");
         _ = vm.RedoCommand.CanExecute(null).Should().BeFalse();
      }

      [TestMethod]
      public void Case11_SecuritySettingsAlertViewModel_OnLanguageChanged_RebuildsTitle()
      {
         using SecuritySettingsAlertViewModel vm = new();
         LocalizationService.Apply(LocalizationService.DefaultLanguageCode, forceRefresh: true);
         vm.OnLanguageChanged();
         string englishTitle = vm.Title;

         AppLanguage satellite = LocalizationService.Shipped.First(l =>
            !string.Equals(l.Code, LocalizationService.DefaultLanguageCode, StringComparison.OrdinalIgnoreCase));
         LocalizationService.Apply(satellite.Code, forceRefresh: true);
         vm.OnLanguageChanged();

         _ = vm.Title.Should().NotBe(englishTitle, because: satellite.Code);
         _ = vm.Title.Should().Be(
            Strings.Format(nameof(Strings.Title_SecuritySettingsAlertsWindow), AppServices.Info.Title),
            because: satellite.Code);

         LocalizationService.Apply(LocalizationService.DefaultLanguageCode, forceRefresh: true);
      }

      [TestMethod]
      public void Case12_TrySelectItem_SelectsServiceAndAccountAfterClearingFilters()
      {
         IService service = _database!.User!.AddService("Target Service");
         IAccount account = service.AddAccount("Target", UnitTestsHelper.Ids("target@test"), "pw-target");
         _ = _database.User.AddService("Other Service");

         using UserServicesViewModel vm = new("Test");
         vm.ServiceFilter = "Other";
         vm.RefreshFilters();

         _ = vm.TrySelectItem(account.ItemId).Should().BeTrue();
         _ = vm.ServiceFilter.Should().BeEmpty();
         _ = vm.SelectedService!.Service.ItemId.Should().Be(service.ItemId);
         _ = vm.SelectedService.SelectedAccount!.Account.ItemId.Should().Be(account.ItemId);

         _ = vm.TrySelectItem(service.ItemId).Should().BeTrue();
         _ = vm.TrySelectItem("S-unknown").Should().BeFalse();
         _ = vm.SelectedService.Should().BeNull();
         _ = vm.TrySelectItem(string.Empty).Should().BeFalse();
      }

      [TestMethod]
      public void Case13_ApplyAlertSummary_ExposesTotalsAndGroupCommands()
      {
         using UserServicesViewModel vm = new("Test");

         vm.ApplyAlertSummary(AlertSummary.Empty);

         _ = vm.HasAlerts.Should().BeFalse();
         _ = vm.ShowAlerts.Should().Be(Strings.Format(nameof(Strings.Msg_ShowAlerts), 0));

         foreach (AlertGroup group in Enum.GetValues<AlertGroup>())
         {
            _ = vm.CommandFor(group).Should().NotBeNull();
         }

         _ = vm.CommandFor(AlertGroup.LeakedPasswords).Should().BeSameAs(vm.ShowLeakedPasswordAlertsCommand);
      }

      [TestMethod]
      /*
       * Ctrl+Shift+L copies the selected identifier, and Ctrl+Shift+P the
       * selected account's password, the edit in progress committed first.
       * Without a selected account or identifier, nothing is copied.
      */
      public void Case14_WindowCopyCommands_CopyFromTheSelectedAccount()
      {
         _database!.User!.Settings.CleaningClipboardTimeout = 21;
         IService service = _database.User.AddService("Copy Service");
         _ = service.AddAccount("Copy", UnitTestsHelper.Ids("first@test", "second@test"), "pw-copy");
         FakeClipboardService clipboard = ViewModelTestServices.Clipboard;

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();

         // RefreshFilters selects the first service and its first account.
         vm.SelectedService = null;
         vm.CopyIdentifierCommand.Execute(null);
         vm.CopyPasswordCommand.Execute(null);
         _ = clipboard.Texts.Should().BeEmpty("no account is selected");

         vm.SelectedService = vm.Services.Single();
         AccountViewModel account = vm.SelectedService.Accounts.Single();
         vm.SelectedService.SelectedAccount = account;
         account.LoadIdentifiers();
         account.SelectedIdentifier = null;

         vm.CopyIdentifierCommand.Execute(null);
         _ = clipboard.Texts.Should().BeEmpty("no identifier is selected");

         account.SelectedIdentifier = account.Identifiers[1];
         vm.CopyIdentifierCommand.Execute(null);
         _ = clipboard.Texts.Should().Equal("second@test");
         _ = clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(21));

         FakeSecretInput input = new() { Value = "pw-typed" };
         account.AttachPasswordInput(input);
         vm.CopyPasswordCommand.Execute(null);

         _ = account.Password.Should().Be("pw-typed");
         _ = clipboard.Texts.Should().Equal("second@test", "pw-typed");
         _ = clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(21));
      }

      [TestMethod]
      /*
       * Showing an account edits nothing, whatever the number of its identifiers.
       * The blank row of an empty account is stored once it is typed in.
      */
      public void Case15_LoadIdentifiers_RebuildsRowsAndAddsBlankForEmptyAccount()
      {
         IService service = _database!.User!.AddService("Load Service");
         IAccount filled = service.AddAccount("Filled", UnitTestsHelper.Ids("a@test", "b@test"), "pw-a");
         IAccount empty = service.AddAccount("Empty", UnitTestsHelper.Ids(), "pw-b");
         _database.Save();

         using AccountViewModel filledVm = new(filled);
         filledVm.LoadIdentifiers();
         filledVm.LoadIdentifiers();
         _ = filledVm.Identifiers.Select(i => i.Identifier).Should().Equal("a@test", "b@test");

         using AccountViewModel emptyVm = new(empty);
         emptyVm.LoadIdentifiers();
         _ = emptyVm.Identifiers.Should().ContainSingle().Which.Identifier.Should().BeEmpty();
         _ = emptyVm.AccountDisplay.Should().Be("Empty");
         _ = _database.User.HasChanged().Should().BeFalse();

         emptyVm.Identifiers[0].Identifier = "c@test";
         _ = empty.Identifiers.Select(i => i.Value).Should().Equal("c@test");
      }

      [TestMethod]
      public void Case16_AttentionOnly_HidesTheSelectedServiceWithoutAlert()
      {
         IUser user = _database!.User!;
         IAccount alpha = user.AddService("Alpha").AddAccount("A", UnitTestsHelper.Ids("a@test"), "pw-a-123456");
         _ = user.AddService("Beta").AddAccount("B", UnitTestsHelper.Ids("b@test"), "pw-b-123456");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();
         vm.ApplyAlerts([new FakeAccountsAlert(alpha)]);
         vm.SelectedService = vm.Services.Single(s => s.ServiceName == "Beta");

         vm.AttentionOnly = true;
         vm.RefreshFilters();

         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Alpha");
         _ = vm.SelectedService!.ServiceName.Should().Be("Alpha");
      }

      [TestMethod]
      public void Case17_AttentionOnly_KeepsTheServiceBeingFixedUntilAnotherIsChosen()
      {
         IUser user = _database!.User!;
         IAccount alpha = user.AddService("Alpha").AddAccount("A", UnitTestsHelper.Ids("a@test"), "pw-a-123456");
         IAccount gamma = user.AddService("Gamma").AddAccount("G", UnitTestsHelper.Ids("g@test"), "pw-g-123456");
         _ = user.AddService("Beta").AddAccount("B", UnitTestsHelper.Ids("b@test"), "pw-b-123456");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();
         vm.ApplyAlerts([new FakeAccountsAlert(alpha, gamma)]);
         vm.AttentionOnly = true;
         vm.RefreshFilters();
         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Alpha", "Gamma");

         // Fixing the selected service clears its alert: it stays shown and selected.
         vm.SelectedService = vm.Services.Single(s => s.ServiceName == "Alpha");
         vm.ApplyAlerts([new FakeAccountsAlert(gamma)]);
         vm.RefreshFilters();
         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Alpha", "Gamma");
         _ = vm.SelectedService!.ServiceName.Should().Be("Alpha");

         // Once another service is chosen, the fixed one leaves the list.
         vm.SelectedService = vm.Services.Single(s => s.ServiceName == "Gamma");
         vm.RefreshFilters();
         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Gamma");
         _ = vm.SelectedService!.ServiceName.Should().Be("Gamma");
      }

      [TestMethod]
      public void Case18_AttentionOnly_TurnedOnAgain_DropsTheFixedService()
      {
         IUser user = _database!.User!;
         IAccount alpha = user.AddService("Alpha").AddAccount("A", UnitTestsHelper.Ids("a@test"), "pw-a-123456");
         IAccount gamma = user.AddService("Gamma").AddAccount("G", UnitTestsHelper.Ids("g@test"), "pw-g-123456");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();
         vm.ApplyAlerts([new FakeAccountsAlert(alpha, gamma)]);
         vm.AttentionOnly = true;
         vm.RefreshFilters();
         vm.SelectedService = vm.Services.Single(s => s.ServiceName == "Alpha");
         vm.ApplyAlerts([new FakeAccountsAlert(gamma)]);
         vm.RefreshFilters();
         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Alpha", "Gamma");

         // Still selected, but no longer needing attention: turning the filter
         // off and on again hides it like any other service without an alert.
         vm.AttentionOnly = false;
         vm.RefreshFilters();
         _ = vm.SelectedService!.ServiceName.Should().Be("Alpha");
         vm.AttentionOnly = true;
         vm.RefreshFilters();

         _ = vm.Services.Select(s => s.ServiceName).Should().Equal("Gamma");
         _ = vm.SelectedService!.ServiceName.Should().Be("Gamma");
      }

      [TestMethod]
      public void Case19_ApplyNotifiedAlerts_UpdatesTheButtonTheServicesAndTheMenu()
      {
         IUser user = _database!.User!;
         IAccount alpha = user.AddService("Alpha").AddAccount("A", UnitTestsHelper.Ids("a@test"), "pw-a-123456");
         _ = user.AddService("Beta").AddAccount("B", UnitTestsHelper.Ids("b@test"), "pw-b-123456");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();

         vm.ApplyNotifiedAlerts([new FakeAccountsAlert(alpha)]);

         _ = vm.AlertCount.Should().Be(1);
         _ = vm.HasAlerts.Should().BeTrue();
         _ = vm.ShowWeakPasswordAlertsSeverity.Should().Be(AlertSeverity.Warning);
         _ = vm.Services.Single(s => s.ServiceName == "Alpha").NeedsAttention.Should().BeTrue();
         _ = vm.Services.Single(s => s.ServiceName == "Beta").NeedsAttention.Should().BeFalse();
         _ = vm.AlertsMenu.Title.Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertTotal), 1));

         AlertsMenuEntry weak = vm.AlertsMenu.Sections.Should().ContainSingle().Which.Entries.Should().ContainSingle().Which;
         _ = weak.Group.Should().Be(AlertGroup.WeakPasswords);
         _ = weak.Subtitle.Should().Be("Alpha");
         _ = weak.Command.Should().BeSameAs(vm.ShowWeakPasswordAlertsCommand);
      }

      [TestMethod]
      public void Case20_ApplyNotifiedAlerts_AfterDispose_ChangesNothing()
      {
         IAccount alpha = _database!.User!.AddService("Alpha").AddAccount("A", UnitTestsHelper.Ids("a@test"), "pw-a-123456");
         UserServicesViewModel vm = new("Test");
         vm.Dispose();

         vm.ApplyNotifiedAlerts([new FakeAccountsAlert(alpha)]);

         _ = vm.AlertCount.Should().Be(0);
         _ = vm.AlertsMenu.Title.Should().BeEmpty();
      }

      [TestMethod]
      public async Task Case21_WarnIfNoAlertsToNotify_WarnsOnlyWhenNoNotificationIsEnabled()
      {
         IUser user = _database!.User!;
         using UserServicesViewModel vm = new("Test");

         user.Settings.AlertsToNotify = new AlertKindList([AlertKinds.DuplicatedPasswords]);
         await vm.WarnIfNoAlertsToNotifyAsync();
         _ = ViewModelTestServices.Dialogs.Warnings.Should().BeEmpty();

         user.Settings.AlertsToNotify = new AlertKindList([]);
         await vm.WarnIfNoAlertsToNotifyAsync();
         _ = ViewModelTestServices.Dialogs.Warnings.Should().Equal(Strings.Msg_NoAlertsToNotify);
      }

      [TestMethod]
      public void Case22_ApplyNotifiedAlerts_OnceTheAlertsClear_HidesTheButtonAndEmptiesTheMenu()
      {
         IAccount alpha = _database!.User!.AddService("Alpha").AddAccount("A", UnitTestsHelper.Ids("a@test"), "pw-a-123456");

         using UserServicesViewModel vm = new("Test");
         vm.RefreshFilters();
         vm.ApplyNotifiedAlerts([new FakeAccountsAlert(alpha)]);

         vm.ApplyNotifiedAlerts([]);

         _ = vm.AlertCount.Should().Be(0);
         _ = vm.HasAlerts.Should().BeFalse();
         _ = vm.Services.Single(s => s.ServiceName == "Alpha").NeedsAttention.Should().BeFalse();
         _ = vm.AlertsMenu.Title.Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertTotal), 0));
         _ = vm.AlertsMenu.Sections.Should().BeEmpty();
         _ = vm.AlertsMenu.HiddenEntries.Should().HaveCount(Enum.GetValues<AlertGroup>().Length);
      }

      [TestMethod]
      public async Task Case23_WarnIfNoAlertsToNotify_AfterDispose_DoesNotWarn()
      {
         _database!.User!.Settings.AlertsToNotify = new AlertKindList([]);
         UserServicesViewModel vm = new("Test");
         vm.Dispose();

         await vm.WarnIfNoAlertsToNotifyAsync();

         _ = ViewModelTestServices.Dialogs.Warnings.Should().BeEmpty();
      }

      [TestMethod]
      public async Task Case24_WarnIfNoAlertsToNotify_OnceTheSessionEnded_DoesNotWarn()
      {
         _database!.User!.Settings.AlertsToNotify = new AlertKindList([]);
         using UserServicesViewModel vm = new("Test");

         AppServices.Session.EndSession(closeDatabase: false);
         _database?.Close();
         _database = null;

         await vm.WarnIfNoAlertsToNotifyAsync();

         _ = ViewModelTestServices.Dialogs.Warnings.Should().BeEmpty();
      }

      [TestMethod]
      public void Case25_ShowHotkeysHint_OnlyWhereKeyboardShortcutsExist()
      {
         using UserServicesViewModel desktop = new("Test");
         _ = desktop.ShowHotkeysHint.Should().BeTrue();

         AppServices.Capabilities = HostCapabilities.Mobile;
         using UserServicesViewModel mobile = new("Test");
         _ = mobile.ShowHotkeysHint.Should().BeFalse();
      }

      private sealed class FakeAccountsAlert(params IAccount[] accounts) : IAccountsAlert
      {
         public IEnumerable<IAccount> Accounts { get; } = accounts;
         public string Source => AlertKinds.SourceCore;
         public string Kind => AlertKinds.WeakAccountPassword;
         public AlertSeverity Severity => AlertSeverity.Warning;
      }
   }
}
