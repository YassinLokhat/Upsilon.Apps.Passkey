using FluentAssertions;
using System.Windows.Input;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Activities;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The dialog contract every host relies on: a ViewModel sets its result and
   /// asks once to be closed, <see cref="IDialogViewModel{TResult}.OnClosed"/>
   /// releases what it holds without clearing the result, and singletons apply
   /// each new request.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class DialogContractTests
   {
      private const string GENERATED = "generated-secret";

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         AppServices.PasswordFactory = new FixedPasswordFactory(GENERATED);
      }

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      public void PasswordGenerator_Insert_CopiesThenClosesOnce_WithThePasswordShown()
      {
         PasswordGeneratorViewModel vm = new() { CheckIfLeaked = false };
         List<string?> resultsAtClose = [];
         vm.CloseRequested += (s, e) =>
         {
            resultsAtClose.Add(vm.Result);
            _ = ViewModelTestServices.Clipboard.LastText.Should().Be(GENERATED, "Insert copies before it closes");
         };

         vm.InsertCommand.Execute(null);
         vm.InsertCommand.Execute(null);

         _ = resultsAtClose.Should().Equal(GENERATED);
         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal(GENERATED);

         vm.OnClosed();
         vm.OnClosed();

         _ = vm.GeneratedPassword.Should().BeEmpty("closing clears the password shown");
         _ = vm.Result.Should().Be(GENERATED, "the host reads the result after the view closed");
      }

      [TestMethod]
      public void PasswordGenerator_InsertWithNothingShown_ClosesWithAnEmptyResult()
      {
         PasswordGeneratorViewModel vm = new() { CheckIfLeaked = false };
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;
         vm.GeneratedPassword = string.Empty;

         vm.InsertCommand.Execute(null);

         _ = closes.Should().Be(1);
         _ = vm.Result.Should().BeEmpty();
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty();
      }

      [TestMethod]
      public void PasswordGenerator_InsertAfterClose_NeitherCopiesNorCloses()
      {
         PasswordGeneratorViewModel vm = new() { CheckIfLeaked = false };
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         vm.OnClosed();
         vm.InsertCommand.Execute(null);

         _ = closes.Should().Be(0);
         _ = vm.Result.Should().BeNull();
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty();
      }

      [TestMethod]
      public void PasswordGenerator_IsActive_IsTheActivationTheHostSets()
      {
         PasswordGeneratorViewModel vm = new() { CheckIfLeaked = false };
         IActivationAware activation = vm;

         activation.IsActive = true;

         _ = vm.IsActive.Should().BeTrue();
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(GENERATED, "the password shown on opening is copied on first activation");
      }

      [TestMethod]
      public async Task VaultPicker_Pick_SetsTheResult_AndAsksToCloseOnce()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.Put(FolderHost.Vault, TestVault.Build("old"));
         VaultPickerViewModel vm = new(host.Vaults, InMemoryVaultFolders.Folder);
         await vm.LoadAsync();
         List<PickedVault?> resultsAtClose = [];
         vm.CloseRequested += (s, e) => resultsAtClose.Add(vm.Result);

         vm.PickCommand.Execute(FolderHost.Vault);
         vm.PickCommand.Execute(FolderHost.Vault);
         vm.OnClosed();
         vm.OnClosed();

         PickedVault picked = new(host.Vaults.Locate(InMemoryVaultFolders.Folder, FolderHost.Vault), FolderHost.Vault);
         _ = resultsAtClose.Should().Equal(picked);
         _ = vm.Result.Should().Be(picked, "the host reads the result after the view closed");
      }

      [TestMethod]
      public async Task VaultPicker_ClosedByTheUser_PicksNothing_AndNeverAsksToClose()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.Put(FolderHost.Vault, TestVault.Build("old"));
         VaultPickerViewModel vm = new(host.Vaults, InMemoryVaultFolders.Folder);
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         // The folder can answer once the view is gone.
         host.Folders.Once("List", vm.OnClosed);
         await vm.LoadAsync();
         vm.PickCommand.Execute(FolderHost.Vault);

         _ = closes.Should().Be(0);
         _ = vm.Result.Should().BeNull();
      }

      [TestMethod]
      public void QrCode_Expiry_ClearsTheMatrixBeforeAskingToClose()
      {
         FakeTimerFactory timers = new();
         QrCodeViewModel vm = new("secret", 1000, timers);
         List<int> sizesAtClose = [];
         vm.CloseRequested += (s, e) => sizesAtClose.Add(vm.Size);

         timers.Last!.Fire();
         timers.Last.Fire();

         _ = sizesAtClose.Should().Equal(0);
         _ = vm.Result.Should().BeTrue();
      }

      [TestMethod]
      public void QrCode_ClosedByTheUser_ClearsTheMatrix_AndNeverAsksToClose()
      {
         FakeTimerFactory timers = new();
         QrCodeViewModel vm = new("secret", 1000, timers);
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         vm.OnClosed();
         vm.OnClosed();
         timers.Last!.Fire();

         _ = closes.Should().Be(0);
         _ = vm.IsClosed.Should().BeTrue();
         _ = vm.Modules.Should().BeEmpty();
         _ = timers.Last.IsDisposed.Should().BeTrue();
         _ = vm.Result.Should().BeTrue("the code was shown");
      }

      [TestMethod]
      public void CredentialsConfirmation_LastFactor_SetsTheResult_AndAsksToCloseOnce()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one", "two"], isNew: false);
         List<bool> resultsAtClose = [];
         vm.CloseRequested += (s, e) => resultsAtClose.Add(vm.Result);

         _ = vm.ValidateCredentials("alice").Should().BeFalse();
         _ = vm.ValidateCredentials("one").Should().BeFalse();
         _ = resultsAtClose.Should().BeEmpty();
         _ = vm.ValidateCredentials("two").Should().BeTrue();
         _ = vm.ValidateCredentials("two").Should().BeFalse("the sequence is complete");

         // Escape, then the whole sequence again: completion is final.
         vm.ClearCredentials();
         _ = vm.ValidateCredentials("alice").Should().BeFalse();
         _ = vm.ValidateCredentials("one").Should().BeFalse();
         _ = vm.ValidateCredentials("two").Should().BeFalse("the sequence completed once already");

         _ = resultsAtClose.Should().Equal(true);

         vm.OnClosed();
         vm.OnClosed();

         _ = vm.Result.Should().BeTrue("neither Escape nor closing clears it");
      }

      [TestMethod]
      public void CredentialsConfirmation_HostClosingInsideCloseRequested_StillCompletes()
      {
         // WPF closes the window while CloseRequested is raised: OnClosed runs
         // before ValidateCredentials returns.
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: true);
         vm.CloseRequested += (s, e) => vm.OnClosed();

         _ = vm.ValidateCredentials("alice").Should().BeFalse();
         _ = vm.ValidateCredentials("one").Should().BeTrue();

         _ = vm.Result.Should().BeTrue();
         _ = vm.ValidateCredentials("alice").Should().BeFalse("the sequence is complete and the digests are released");
      }

      [TestMethod]
      public void CredentialsConfirmation_PoisonedSequence_NeverCloses_UntilEscape()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: false);
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         _ = vm.ValidateCredentials("bob").Should().BeFalse();
         _ = vm.ValidateCredentials("alice").Should().BeFalse();
         _ = vm.ValidateCredentials("one").Should().BeFalse();

         _ = closes.Should().Be(0);
         _ = vm.Result.Should().BeFalse();

         vm.ClearCredentials();
         _ = vm.ValidateCredentials("alice").Should().BeFalse();
         _ = vm.ValidateCredentials("one").Should().BeTrue();

         _ = closes.Should().Be(1);
      }

      [TestMethod]
      public void CredentialsConfirmation_ClosedBeforeTheEnd_NeverCompletes()
      {
         CredentialsConfirmationViewModel vm = new(["alice", "one"], isNew: false);
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         _ = vm.ValidateCredentials("alice").Should().BeFalse();
         vm.OnClosed();

         _ = vm.ValidateCredentials("one").Should().BeFalse();
         _ = closes.Should().Be(0);
         _ = vm.Result.Should().BeFalse();
      }

      [TestMethod]
      public void InsertIdentifier_Accept_TakesTheIdentifierWhenCalled_AndTheFirstCallWins()
      {
         InsertIdentifierViewModel vm = new([], new Identifier(IdentifierType.Email, "  bob@x.io  "));
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         vm.Accept();
         vm.Identifier = "changed";
         vm.Dismiss();
         vm.Accept();

         _ = closes.Should().Be(1);
         _ = vm.Result.Should().NotBeNull();
         _ = vm.Result!.Type.Should().Be(IdentifierType.Email);
         _ = vm.Result.Value.Should().Be("bob@x.io");

         vm.OnClosed();
         _ = vm.Result.Value.Should().Be("bob@x.io");
      }

      [TestMethod]
      public void InsertIdentifier_Dismiss_ClosesWithoutAnIdentifier_AndTheFirstCallWins()
      {
         InsertIdentifierViewModel vm = new([], null);
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         vm.Dismiss();
         vm.Accept();

         _ = closes.Should().Be(1);
         _ = vm.Result.Should().BeNull();
      }

      [TestMethod]
      public void InsertIdentifier_AfterClose_AcceptAndDismissDoNothing()
      {
         InsertIdentifierViewModel vm = new([], new Identifier(IdentifierType.Username, "alice"));
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         vm.OnClosed();
         vm.OnClosed();
         vm.Accept();
         vm.Dismiss();

         _ = closes.Should().Be(0);
         _ = vm.Result.Should().BeNull();
      }

      [TestMethod]
      public void InsertIdentifier_Submit_PicksTheFirstListedIdentifier_OrAcceptsTheText()
      {
         IIdentifier[] known =
         [
            new Identifier(IdentifierType.Email, "alice@x.io"),
            new Identifier(IdentifierType.Username, "alice"),
         ];
         InsertIdentifierViewModel listed = new(known, null) { Identifier = "ALI" };
         int closes = 0;
         listed.CloseRequested += (s, e) => closes++;

         listed.Submit();

         _ = closes.Should().Be(1);
         _ = listed.Result.Should().Be(new Identifier(IdentifierType.Email, "alice@x.io"));

         InsertIdentifierViewModel typed = new(known, null) { Identifier = "  zed  " };
         _ = typed.Identifiers.Should().BeEmpty();

         typed.Submit();

         _ = typed.Result.Should().Be(new Identifier(IdentifierType.Username, "zed"));
      }

      [TestMethod]
      public void InsertIdentifier_Cancel_EmptiesTheText_ThenDismisses()
      {
         InsertIdentifierViewModel vm = new([], new Identifier(IdentifierType.Username, "alice"));
         int closes = 0;
         vm.CloseRequested += (s, e) => closes++;

         vm.Cancel();
         _ = closes.Should().Be(0);
         _ = vm.Identifier.Should().BeEmpty();

         vm.Cancel();
         _ = closes.Should().Be(1);
         _ = vm.Result.Should().BeNull();
      }

      [TestMethod]
      public void InsertIdentifier_Pick_AcceptsTheListedValue_AndClearEmptiesTheText()
      {
         InsertIdentifierViewModel vm = new([new Identifier(IdentifierType.Email, "a@x.io")], new Identifier(IdentifierType.Email, "typed"));
         _ = vm.Identifiers.Should().BeEmpty();

         vm.ClearCommand.Execute(null);
         _ = vm.Identifier.Should().BeEmpty();
         _ = vm.Identifiers.Should().Equal("a@x.io");

         vm.Pick("a@x.io");
         _ = vm.Result.Should().Be(new Identifier(IdentifierType.Email, "a@x.io"));
      }

      [TestMethod]
      public void AppSettings_Save_AsksToClose_AndOnClosedDropsTheHostHandlers()
      {
         MemorySettingsStore store = new();
         AppServices.Settings = store;
         AppSettingsViewModel vm = new();
         IDialogViewModel<bool> dialog = vm;
         int closes = 0;
         dialog.CloseRequested += (s, e) => closes++;

         vm.SaveCommand.Execute(null);

         _ = closes.Should().Be(1);
         _ = store.SaveCount.Should().Be(1);
         _ = dialog.Result.Should().BeTrue();

         dialog.OnClosed();
         dialog.OnClosed();
         vm.SaveCommand.Execute(null);

         _ = closes.Should().Be(1, "OnClosed disposes the ViewModel");
         _ = dialog.Result.Should().BeTrue();
      }

      [TestMethod]
      public void UserActivities_Apply_ASearchReplacesTheFilters_ThenTheReviewFilterIsSet()
      {
         UserActivitiesViewModel vm = new()
         {
            EventType = ActivityEventType.LoginFailed,
            NeedsReview = true,
         };

         vm.Apply(new ActivitiesRequest(NeedsReview: false, SearchCriteria: "item-1"));

         _ = vm.EventType.Should().Be(ActivityEventType.None, "a search clears the other filters");
         _ = vm.SearchCriteria.Should().Be("item-1");
         _ = vm.NeedsReview.Should().BeFalse();

         vm.EventType = ActivityEventType.LoginFailed;
         vm.Apply(new ActivitiesRequest(NeedsReview: true));

         _ = vm.EventType.Should().Be(ActivityEventType.LoginFailed, "without a search, the filters are kept");
         _ = vm.SearchCriteria.Should().Be("item-1");
         _ = vm.NeedsReview.Should().BeTrue();
      }

      [TestMethod]
      public void AccountPasswordsAlert_Apply_ShowsTheKindAsked()
      {
         AccountPasswordsAlertViewModel vm = new();

         vm.Apply(new AccountPasswordsAlertRequest(AlertKinds.PasswordLeaked));
         _ = vm.Kind.Should().Be(AlertKinds.PasswordLeaked);

         vm.Apply(new AccountPasswordsAlertRequest(AlertKinds.WeakAccountPassword));
         _ = vm.Kind.Should().Be(AlertKinds.WeakAccountPassword);
      }

      [TestMethod]
      public void Singletons_WithNothingToApply_KeepWhatTheyShow()
      {
         DuplicatedPasswordsAlertViewModel duplicates = new();
         using PasskeyQualityAlertViewModel passkeys = new();
         using SecuritySettingsAlertViewModel settings = new();
         DuplicatedPasswordAlertViewModel[] alerts = duplicates.Alerts;
         IssueItemViewModel[] passkeyIssues = passkeys.Issues;
         IssueItemViewModel[] settingsIssues = settings.Issues;

         duplicates.Apply(new DuplicatedPasswordsAlertRequest());
         passkeys.Apply(new PasskeyQualityAlertRequest());
         settings.Apply(new SecuritySettingsAlertRequest());

         _ = duplicates.Alerts.Should().BeSameAs(alerts);
         _ = passkeys.Issues.Should().BeSameAs(passkeyIssues);
         _ = settings.Issues.Should().BeSameAs(settingsIssues);
      }

      [TestMethod]
      public void Singletons_ApplyANullRequest_Throws()
      {
         using PasskeyQualityAlertViewModel passkeys = new();
         using SecuritySettingsAlertViewModel settings = new();
         Action[] applies =
         [
            () => new UserActivitiesViewModel().Apply(null!),
            () => new AccountPasswordsAlertViewModel().Apply(null!),
            () => new DuplicatedPasswordsAlertViewModel().Apply(null!),
            () => passkeys.Apply(null!),
            () => settings.Apply(null!),
         ];

         foreach (Action apply in applies)
         {
            _ = apply.Should().Throw<ArgumentNullException>();
         }
      }

      [TestMethod]
      public void Singletons_ClosedByTheUser_NeverAskToClose_AndWereShown()
      {
         IDialogViewModel<bool>[] dialogs =
         [
            new UserActivitiesViewModel(),
            new AccountPasswordsAlertViewModel(),
            new DuplicatedPasswordsAlertViewModel(),
         ];

         foreach (IDialogViewModel<bool> dialog in dialogs)
         {
            int closes = 0;
            void onClose(object? sender, EventArgs e) => closes++;
            dialog.CloseRequested += onClose;

            dialog.OnClosed();
            dialog.OnClosed();
            dialog.CloseRequested -= onClose;

            _ = closes.Should().Be(0, dialog.GetType().Name);
            _ = dialog.Result.Should().BeTrue(dialog.GetType().Name);
         }
      }

      [TestMethod]
      public void IssueAlerts_Ok_AsksToClose_AndOnClosedDropsTheHostHandlers()
      {
         PasskeyQualityAlertViewModel passkeys = new();
         SecuritySettingsAlertViewModel settings = new();

         _assertOkClosesUntilOnClosed(passkeys, passkeys.OkCommand);
         _assertOkClosesUntilOnClosed(settings, settings.OkCommand);
      }

      [TestMethod]
      public async Task IssueAlerts_OpenSettings_AskToCloseOnceTheSettingsAreClosed()
      {
         using PasskeyQualityAlertViewModel passkeys = new();
         using SecuritySettingsAlertViewModel settings = new();

         await _assertOpensThenCloses(passkeys, passkeys.OpenUserSettingsCommand, typeof(UserSettingsRequest));
         await _assertOpensThenCloses(passkeys, passkeys.OpenAppSettingsCommand, typeof(AppSettingsRequest));
         await _assertOpensThenCloses(settings, settings.OpenUserSettingsCommand, typeof(UserSettingsRequest));
         await _assertOpensThenCloses(settings, settings.OpenAppSettingsCommand, typeof(AppSettingsRequest));
      }

      [TestMethod]
      public async Task IssueAlerts_ClosedWhileTheSettingsAreOpen_NeverAskToClose()
      {
         using PasskeyQualityAlertViewModel passkeys = new();
         using SecuritySettingsAlertViewModel settings = new();

         await _assertClosedWhileOpen(passkeys, passkeys.OpenUserSettingsCommand);
         await _assertClosedWhileOpen(settings, settings.OpenAppSettingsCommand);
      }

      [TestMethod]
      /*
       * What was typed for a new vault, before any login: a short absence keeps it, a late return
       * closes the view and empties it, as it would lock a vault.
       */
      public async Task NewUser_ClosesOnALateReturn_WithWhatWasTyped()
      {
         FakeLifecycle lifecycle = new();
         ManualTimeProvider time = new();
         AppServices.Background = new AppBackground(lifecycle, time);
         using SessionScope scope = SessionScope.Capture();
         using UserSettingsViewModel settings = new(ViewModelTestServices.GetSettingsAccess());
         PasskeyEntryViewModel passkey = settings.Passkeys.Entries.Single();
         FakeSecretInput input = new();
         passkey.Attach(input);
         input.Value = "typed";
         FakeDialogHostView view = new();
         Task<bool> dialog = DialogRunner.RunAsync(settings, view, scope);

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS - 1);
         _ = view.IsShown.Should().BeTrue();
         _ = passkey.Reveal().Should().Be("typed");

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);
         _ = view.IsShown.Should().BeFalse();
         _ = settings.Passkeys.Entries.Should().BeEmpty();
         _ = passkey.Reveal().Should().BeEmpty();
         _ = input.Value.Should().BeEmpty();
         _ = (await dialog).Should().BeFalse();
      }

      [TestMethod]
      /*
       * The same for the password that the generator shows, opened from the login.
       */
      public async Task PasswordGenerator_ClosesOnALateReturn_WithItsPassword()
      {
         FakeLifecycle lifecycle = new();
         ManualTimeProvider time = new();
         AppServices.Background = new AppBackground(lifecycle, time);
         using SessionScope scope = SessionScope.Capture();
         PasswordGeneratorViewModel generator = new() { CheckIfLeaked = false };
         FakeDialogHostView view = new();
         Task<string?> dialog = DialogRunner.RunAsync(generator, view, scope);

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS - 1);
         _ = view.IsShown.Should().BeTrue();
         _ = generator.GeneratedPassword.Should().Be(GENERATED);

         _leaveFor(lifecycle, time, AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);
         _ = view.IsShown.Should().BeFalse();
         _ = generator.GeneratedPassword.Should().BeEmpty();
         _ = (await dialog).Should().BeNull();
      }

      [TestMethod]
      public void ConfirmCredentialsRequest_ToString_ShowsNoCredential()
      {
         ConfirmCredentialsRequest request = new(new CredentialsConfirmationViewModel(["alice", "pass-1"], isNew: true));

         _ = request.ToString().Should().Be(nameof(ConfirmCredentialsRequest));
      }

      private static void _leaveFor(FakeLifecycle lifecycle, ManualTimeProvider time, int seconds)
      {
         lifecycle.Background();
         time.Advance(TimeSpan.FromSeconds(seconds));
         lifecycle.Resume();
      }

      private static void _assertOkClosesUntilOnClosed(IDialogViewModel<bool> dialog, ICommand ok)
      {
         int closes = 0;
         dialog.CloseRequested += (s, e) => closes++;

         ok.Execute(null);
         _ = closes.Should().Be(1);

         dialog.OnClosed();
         dialog.OnClosed();
         ok.Execute(null);

         _ = closes.Should().Be(1, "OnClosed disposes the ViewModel");
         _ = dialog.Result.Should().BeTrue();
      }

      // The settings open first; the alert asks to close once they are closed.
      private static async Task _assertOpensThenCloses(IDialogViewModel<bool> dialog, ICommand open, Type request)
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         int closes = 0;
         void onClose(object? sender, EventArgs e) => closes++;
         dialog.CloseRequested += onClose;
         dialogs.Showing = _ => closes.Should().Be(0, "the alert stays open while the settings are");

         await ((AsyncRelayCommand)open).ExecuteAsync(null);

         dialog.CloseRequested -= onClose;
         dialogs.Showing = null;
         _ = dialogs.ShownRequests[^1].Should().BeOfType(request);
         _ = closes.Should().Be(1);
      }

      // The session ends while the settings are open: the host closes the alert,
      // which then asks nothing more.
      private static async Task _assertClosedWhileOpen(IDialogViewModel<bool> dialog, ICommand open)
      {
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         int closes = 0;
         dialog.CloseRequested += (s, e) => closes++;
         dialogs.Showing = _ => dialog.OnClosed();

         await ((AsyncRelayCommand)open).ExecuteAsync(null);

         dialogs.Showing = null;
         _ = dialogs.ShownRequests.Should().NotBeEmpty();
         _ = closes.Should().Be(0);
      }

      /// <summary>Answers every generation at once with the same password; nothing is leaked.</summary>
      private sealed class FixedPasswordFactory(string generated) : IPasswordFactory
      {
         public bool HasLocalFilter => false;
         public string UpperAlphabetic => "ABC";
         public string LowerAlphabetic => "abc";
         public string Numeric => "123";
         public string SpecialChars => "#";

         public string GeneratePassword(int length, string alphabet, bool checkIfLeaked = true) => generated;

         public Task<string> GeneratePasswordAsync(int length, string alphabet, bool checkIfLeaked = true, CancellationToken cancellationToken = default)
            => Task.FromResult(generated);

         public bool PasswordLeaked(string password) => false;

         public Task<bool> PasswordLeakedAsync(string password, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
      }

      private sealed class MemorySettingsStore : IAppSettingsStore
      {
         public AppSettings Current { get; set; } = new() { DefaultDatabaseDirectory = Path.GetTempPath() };

         public string ConfigFilePath => "config.json";

         public int SaveCount { get; private set; }

         public bool Load() => true;

         public void Save() => SaveCount++;

         public AppSettings CreateDefault() => new() { DefaultDatabaseDirectory = Path.GetTempPath() };
      }
   }
}
