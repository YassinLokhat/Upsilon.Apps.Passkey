using System.ComponentModel;
using System.Windows.Input;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Service / account / identifier / password editors over a real vault session.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class VaultEditorViewModelsTests
   {
      private const string TestUsername = nameof(VaultEditorViewModelsTests);

      private IDatabase? _database;
      private RecordingLauncher _launcher = new();

      private IUser _user => _database!.User!;

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         _launcher = new RecordingLauncher();
         AppServices.Launcher = _launcher;

         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         _database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TestUsername);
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
      /*
       * Account fields write through to the model, mark the display dirty and
       * raise the matching state notifications; options toggle their flags.
      */
      public void Case01_AccountFields_WriteThroughAndNotify()
      {
         IService service = _user.AddService("Mail");
         IAccount account = service.AddAccount("Work", UnitTestsHelper.Ids("alice@test"), "pw-1");
         _database!.Save();

         using AccountViewModel vm = new(account);
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         _ = vm.AccountDisplay.Should().Be("Work alice@test");
         _ = vm.AccountId.Should().Contain(account.ItemId);
         _ = vm.ToString().Should().NotStartWith("* ");

         vm.Label = "Home";
         vm.Label = "Home";
         vm.Notes = "some notes";
         vm.Password = "pw-2";
         _ = account.Label.Should().Be("Home");
         _ = account.Notes.Should().Be("some notes");
         _ = account.Password.Should().Be("pw-2");
         _ = vm.AccountDisplay.Should().StartWith("* ");
         _ = vm.ToString().Should().StartWith("* ");
         _ = changed.Should().Contain([nameof(vm.Label), "LabelState", nameof(vm.Notes), nameof(vm.Password), nameof(vm.AccountDisplay)]);
         _ = vm.PasswordState.Should().Be(FieldVisualState.Dirty);

         vm.RemindPasswordUpdate = true;
         _ = vm.RemindPasswordUpdateDelay.Should().Be(2);
         vm.RemindPasswordUpdateDelay = 6;
         _ = vm.RemindPasswordUpdate.Should().BeTrue();
         vm.RemindPasswordUpdate = false;
         _ = account.PasswordUpdateReminderDelay.Should().Be(0);

         foreach ((Func<bool> get, Action<bool> set, AccountOption flag) in new (Func<bool>, Action<bool>, AccountOption)[]
         {
            (() => vm.WarnPasswordLeak, v => vm.WarnPasswordLeak = v, AccountOption.WarnIfPasswordLeaked),
            (() => vm.WarnIfDuplicatedPassword, v => vm.WarnIfDuplicatedPassword = v, AccountOption.WarnIfDuplicatedPassword),
            (() => vm.WarnIfWeakPassword, v => vm.WarnIfWeakPassword = v, AccountOption.WarnIfWeakPassword),
         })
         {
            set(true);
            set(true);
            _ = get().Should().BeTrue();
            _ = account.Options.HasFlag(flag).Should().BeTrue();
            set(false);
            _ = account.Options.HasFlag(flag).Should().BeFalse();
         }

         _ = vm.PasswordLeaked.Should().BeFalse();
         _ = vm.PasswordWeak.Should().BeFalse();

         changed.Clear();
         vm.OnLanguageChanged();
         vm.OnThemeChanged();
         _ = changed.Should().Contain([nameof(vm.AccountId), nameof(vm.LabelState), nameof(vm.PasswordState), nameof(vm.NotesState)]);
      }

      [TestMethod]
      /*
       * Password history lists the newest first, skips the trailing empty entry
       * and its rows copy / show the secret; Clear empties a row, which then has
       * nothing to copy nor show.
      */
      public void Case02_PasswordHistory_CopiesAndShowsSecrets()
      {
         IAccount account = _user.AddService("Bank").AddAccount("Main", UnitTestsHelper.Ids("bob"), "first");
         account.Password = "second";
         _user.Settings.ShowPasswordDelay = 1234;

         using AccountViewModel vm = new(account);
         PasswordViewModel[] passwords = vm.Passwords;

         _ = passwords.Select(p => p.Password).Should().ContainInOrder("second", "first");
         _ = passwords.Should().OnlyContain(p => !string.IsNullOrEmpty(p.UpdateDate));

         passwords[0].CopyCommand.Execute(null);
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be("second");

         passwords[0].ShowQrCodeCommand.Execute(null);
         ShowQrCodeRequest qr = ViewModelTestServices.Dialogs.ShownRequests.OfType<ShowQrCodeRequest>().Single();
         _ = qr.Content.Should().Be("second");
         _ = qr.DelayMilliseconds.Should().Be(1234);
         _ = qr.ToString().Should().Be(nameof(ShowQrCodeRequest));

         passwords[0].Clear();
         _ = passwords[0].Password.Should().BeEmpty();
         passwords[0].CopyCommand.Execute(null);
         _ = ViewModelTestServices.Clipboard.Texts.Should().ContainSingle("an empty secret is not copied");
         passwords[0].ShowQrCodeCommand.Execute(null);
         _ = ViewModelTestServices.Dialogs.ShownRequests.OfType<ShowQrCodeRequest>().Should().ContainSingle("an empty secret is not shown");
      }

      [TestMethod]
      /*
       * Identifier rows: add, select, move, copy, show as QR, edit through the
       * picker and delete; the last row cannot be removed.
      */
      public async Task Case03_AccountIdentifiers_CommandsEditTheModel()
      {
         IAccount account = _user.AddService("Forum").AddAccount("Me", UnitTestsHelper.Ids("first@test", "second@test"), "pw");
         using AccountViewModel vm = new(account);
         vm.LoadIdentifiers();
         _ = vm.Identifiers.Select(i => i.Identifier).Should().Equal("first@test", "second@test");

         // No selection: every selection command is a no-op.
         foreach (ICommand command in new[] { vm.MoveIdentifierUpCommand, vm.MoveIdentifierDownCommand, vm.DeleteIdentifierCommand, vm.CopyIdentifierCommand })
         {
            command.Execute(null);
         }

         _ = account.Identifiers.Should().HaveCount(2);

         vm.SelectedIdentifier = vm.Identifiers[0];
         vm.MoveIdentifierDownCommand.Execute(null);
         _ = account.Identifiers.Select(i => i.Value).Should().Equal("second@test", "first@test");
         _ = vm.SelectedIdentifier!.Identifier.Should().Be("first@test");
         vm.MoveIdentifierDownCommand.Execute(null);
         _ = vm.SelectedIdentifier.Identifier.Should().Be("first@test", "the last row cannot move down");
         vm.MoveIdentifierUpCommand.Execute(null);
         _ = account.Identifiers.Select(i => i.Value).Should().Equal("first@test", "second@test");
         vm.MoveIdentifierUpCommand.Execute(null);
         _ = vm.MoveIdentifier(-1, 0).Should().BeFalse();

         vm.CopyIdentifierCommand.Execute(null);
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be("first@test");

         await ((AsyncRelayCommand)vm.ShowQrCodeIdentifierCommand).ExecuteAsync(null);
         _ = ViewModelTestServices.Dialogs.ShownRequests.OfType<ShowQrCodeRequest>().Single().Content.Should().Be("first@test");

         // The picker returns a phone number for the new row.
         ViewModelTestServices.Dialogs.ViewResults[typeof(InsertIdentifierRequest)] = new Identifier(IdentifierType.PhoneNumber, "+33600000000");
         await ((AsyncRelayCommand)vm.AddIdentifierCommand).ExecuteAsync(null);
         _ = vm.Identifiers.Should().HaveCount(3);
         _ = vm.SelectedIdentifier!.Identifier.Should().Be("+33600000000");
         _ = account.Identifiers.Select(i => i.Value).Should().Contain("+33600000000");
         InsertIdentifierRequest picker = ViewModelTestServices.Dialogs.ShownRequests.OfType<InsertIdentifierRequest>().Single();
         _ = picker.Identifiers.Select(i => i.Value).Should().Contain("first@test");

         // An empty pick leaves the row alone.
         ViewModelTestServices.Dialogs.ViewResults[typeof(InsertIdentifierRequest)] = null;
         await AccountViewModel.EditIdentifierAsync(vm.Identifiers[0]);
         _ = vm.Identifiers[0].Identifier.Should().Be("first@test");

         vm.DeleteIdentifierCommand.Execute(null);
         _ = vm.Identifiers.Should().HaveCount(2);
         _ = vm.SelectedIdentifier.Should().Be(vm.Identifiers[1]);
         vm.DeleteIdentifierCommand.Execute(null);
         vm.DeleteIdentifierCommand.Execute(null);
         _ = vm.Identifiers.Should().ContainSingle("the last identifier stays");
         _ = vm.RemoveIdentifier(vm.Identifiers[0]).Should().BeFalse();

         vm.OnLanguageChanged();
         vm.OnThemeChanged();
         vm.SyncFromModel();
         _ = vm.Identifiers.Should().BeEmpty();

         await ((AsyncRelayCommand)vm.ViewActivitiesCommand).ExecuteAsync(null);
         ActivitiesRequest activities = ViewModelTestServices.Dialogs.ShownRequests.OfType<ActivitiesRequest>().Single();
         _ = activities.SearchCriteria.Should().Be(account.ItemId);
         _ = activities.NeedsReview.Should().BeFalse();
      }

      [TestMethod]
      /*
       * An account without identifiers gets one blank row, and without a dialog
       * service the identifier picker does nothing.
      */
      public async Task Case04_EmptyAccount_GetsBlankRow()
      {
         IAccount account = _user.AddService("Empty").AddAccount("Nobody", []);
         using AccountViewModel vm = new(account);

         vm.LoadIdentifiers();
         _ = vm.Identifiers.Should().ContainSingle();
         _ = vm.Identifiers[0].Identifier.Should().BeEmpty();

         AppServices.Dialogs = null;
         await AccountViewModel.EditIdentifierAsync(vm.Identifiers[0]);
         await AccountViewModel.ShowActivitiesAsync(account.ItemId);
         await Upsilon.Apps.Passkey.GUI.Presentation.Services.ClipboardPolicy.ShowQrCodeAsync("secret");
         Func<Task> nullIdentifier = () => AccountViewModel.EditIdentifierAsync(null!);
         _ = await nullIdentifier.Should().ThrowAsync<ArgumentNullException>();

         vm.Dispose();
         vm.Dispose();
      }

      [TestMethod]
      /*
       * Identifier rows detect their type while typing, expose localized labels
       * and glyphs, and flag only the edited row as dirty.
      */
      public void Case05_IdentifierRow_DetectsTypeAndDirtyState()
      {
         IAccount account = _user.AddService("Types").AddAccount("T", UnitTestsHelper.Ids("someone"), "pw");
         IdentifierViewModel row = new(account, account.Identifiers.First());
         List<string?> changed = [];
         row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         _ = row.Type.Should().Be(IdentifierType.Username);
         _ = row.TypeGlyph.Should().Be(IdentifierViewModel.TypeGlyphs[IdentifierType.Username]);
         _ = row.IdentifierState.Should().Be(row.IdentifierState);

         row.Identifier = "someone@test.com";
         _ = row.Type.Should().Be(IdentifierType.Email);
         row.Identifier = "someone@test.com";
         row.Identifier = null!;
         _ = row.Identifier.Should().BeEmpty();

         row.Type = IdentifierType.Passkey;
         row.Identifier = "not detected";
         _ = row.Type.Should().Be(IdentifierType.Passkey, "explicit kinds are not re-detected");
         _ = row.ToIdentifier().Should().Be(new Identifier(IdentifierType.Passkey, "not detected"));

         row.Refresh();
         row.OnThemeChanged();
         row.OnLanguageChanged();
         _ = changed.Should().Contain([nameof(row.Type), nameof(row.TypeGlyph), nameof(row.TypeLabel), nameof(row.IdentifierState)]);

         foreach (IdentifierTypeChoice choice in IdentifierViewModel.FilterTypeChoices)
         {
            _ = IdentifierViewModel.GetTypeLabel(choice.Type).Should().NotBeNullOrEmpty();
            _ = choice.Display.Should().Be(choice.Glyph);
            _ = choice.ToString().Should().Be(choice.Glyph);
         }

         _ = IdentifierViewModel.GetTypeLabel((IdentifierType)200).Should().BeEmpty();
         row.Type = (IdentifierType)200;
         _ = row.TypeGlyph.Should().BeEmpty();

         IdentifierViewModel blank = new(account, "+33611111111");
         _ = blank.Type.Should().Be(IdentifierType.PhoneNumber);
      }

      [TestMethod]
      /*
       * Service fields write through; the URL keeps http(s) and partial values,
       * clears on blank and refuses other absolute schemes.
      */
      public void Case06_ServiceFields_WriteThroughWithUrlAllowlist()
      {
         IService service = _user.AddService("Shop");
         _database!.Save();
         using ServiceViewModel vm = new(service);
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         _ = vm.ServiceDisplay.Should().Be("Shop");
         _ = vm.ServiceId.Should().Contain(service.ItemId);
         _ = vm.ToString().Should().NotStartWith("* ");

         vm.ServiceName = "Store";
         vm.ServiceName = "Store";
         vm.Notes = "n";
         vm.Notes = "n";
         _ = service.ServiceName.Should().Be("Store");
         _ = service.Notes.Should().Be("n");
         _ = vm.ServiceDisplay.Should().StartWith("* ");
         _ = vm.ToString().Should().StartWith("* ");

         vm.Url = "https://shop.example";
         _ = service.Url.Should().Be(new Uri("https://shop.example"));
         vm.Url = "https://shop.example";
         vm.Url = "file:///c:/windows";
         _ = vm.Url.Should().Be("https://shop.example", "non-http(s) schemes are refused");
         vm.Url = "shop.exa";
         _ = vm.Url.Should().Be("shop.exa");
         vm.Url = " ";
         _ = service.Url.Should().BeNull();
         _ = vm.Url.Should().BeEmpty();

         _ = changed.Should().Contain([nameof(vm.ServiceName), nameof(vm.ServiceNameState), nameof(vm.Url), nameof(vm.Notes), nameof(vm.ServiceDisplay)]);
         _ = vm.UrlState.Should().Be(FieldVisualState.Default);

         changed.Clear();
         vm.OnLanguageChanged();
         vm.OnThemeChanged();
         _ = changed.Should().Contain([nameof(vm.ServiceId), nameof(vm.ServiceNameState), nameof(vm.UrlState), nameof(vm.NotesState)]);
      }

      [TestMethod]
      /*
       * Opening the URL: blank does nothing, https opens directly, http asks
       * first, and a refused scheme reports an error.
      */
      public async Task Case07_OpenUrl_FollowsTheSchemePolicy()
      {
         IService service = _user.AddService("Web");
         using ServiceViewModel vm = new(service);
         AsyncRelayCommand open = (AsyncRelayCommand)vm.OpenUrlCommand;

         await open.ExecuteAsync(null);
         _ = _launcher.Opened.Should().BeEmpty();

         vm.Url = "https://web.example/";
         await open.ExecuteAsync(null);
         _ = _launcher.Opened.Should().Equal(new Uri("https://web.example/"));

         vm.Url = "http://web.example/";
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         await open.ExecuteAsync(null);
         _ = _launcher.Opened.Should().HaveCount(1);
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         await open.ExecuteAsync(null);
         _ = _launcher.Opened.Should().HaveCount(2);

         AppServices.Launcher = null;
         await open.ExecuteAsync(null);

         vm.Url = "web.example";
         await open.ExecuteAsync(null);
         _ = ViewModelTestServices.Dialogs.LastError.Should().NotBeNull();

         await ((AsyncRelayCommand)vm.ViewActivitiesCommand).ExecuteAsync(null);
         _ = ViewModelTestServices.Dialogs.ShownRequests.OfType<ActivitiesRequest>().Single().SearchCriteria.Should().Be(service.ItemId);
      }

      [TestMethod]
      /*
       * Accounts: add through the picker, filter, move, delete after
       * confirmation, and follow model changes.
      */
      public async Task Case08_ServiceAccounts_AddFilterMoveDelete()
      {
         IService service = _user.AddService("Social");
         IAccount alpha = service.AddAccount("Alpha", UnitTestsHelper.Ids("alpha@test"), "a");
         _ = service.AddAccount("Beta", UnitTestsHelper.Ids("beta"), "b");
         using ServiceViewModel vm = new(service);
         vm.ApplyFilters(string.Empty, string.Empty, false, IdentifierViewModel.AllIdentifierType);
         _ = vm.Accounts.Should().HaveCount(2);
         _ = vm.SelectedAccount.Should().Be(vm.Accounts[0]);

         // Cancelled picker: nothing added.
         _ = (await vm.AddAccountAsync()).Should().BeNull();

         ViewModelTestServices.Dialogs.ViewResults[typeof(InsertIdentifierRequest)] = new Identifier(IdentifierType.Email, "gamma@test");
         await ((AsyncRelayCommand)vm.AddAccountCommand).ExecuteAsync(null);
         _ = service.Accounts.Should().HaveCount(3);
         _ = vm.Accounts.Select(a => a.Account).Should().Equal(service.Accounts, "the account is listed where the vault holds it");
         _ = vm.Accounts[^1].Account.Identifiers.Single().Value.Should().Be("gamma@test");
         _ = vm.SelectedAccount.Should().Be(vm.Accounts[^1]);

         vm.ApplyFilters("alpha", string.Empty, false, IdentifierViewModel.AllIdentifierType);
         _ = vm.Accounts.Select(a => a.Account).Should().Equal(alpha);
         vm.ApplyFilters(string.Empty, "nomatch-at-all", false, IdentifierType.PhoneNumber);
         _ = vm.Accounts.Should().BeEmpty("a type filter keeps an empty match empty");
         _ = vm.SelectedAccount.Should().BeNull();
         vm.ApplyFilters(string.Empty, "nomatch-at-all", false, IdentifierViewModel.AllIdentifierType);
         _ = vm.Accounts.Should().HaveCount(3, "a text-only miss still lists every account");

         vm.SelectedAccount = null;
         vm.MoveAccountUpCommand.Execute(null);
         vm.MoveAccountDownCommand.Execute(null);
         await ((AsyncRelayCommand)vm.DeleteAccountCommand).ExecuteAsync(null);
         _ = service.Accounts.Should().HaveCount(3);

         vm.SelectedAccount = vm.Accounts[0];
         IAccount moved = vm.SelectedAccount.Account;
         vm.MoveAccountDownCommand.Execute(null);
         _ = service.Accounts.ElementAt(1).Should().Be(moved);
         vm.MoveAccountUpCommand.Execute(null);
         _ = service.Accounts.First().Should().Be(moved);
         vm.MoveAccountUpCommand.Execute(null);
         _ = vm.MoveAccount(0, 5).Should().BeFalse();

         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         await ((AsyncRelayCommand)vm.DeleteAccountCommand).ExecuteAsync(null);
         _ = service.Accounts.Should().HaveCount(3);
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         await ((AsyncRelayCommand)vm.DeleteAccountCommand).ExecuteAsync(null);
         _ = service.Accounts.Should().HaveCount(2).And.NotContain(moved);
         _ = vm.SelectedAccount.Should().Be(vm.Accounts[0]);

         vm.SelectedAccount = vm.Accounts[^1];
         await ((AsyncRelayCommand)vm.DeleteAccountCommand).ExecuteAsync(null);
         _ = vm.SelectedAccount.Should().Be(vm.Accounts[^1]);

         // Editing an account through its VM refreshes the service display.
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
         vm.Accounts[0].Label = "renamed";
         _ = changed.Should().Contain(nameof(vm.ServiceDisplay));

         // Model change behind the VM (undo/redo).
         _ = service.AddAccount("Delta", UnitTestsHelper.Ids("delta"), "d");
         service.DeleteAccount(vm.Accounts[0].Account);
         vm.SyncFromModel();
         vm.ApplyFilters(string.Empty, string.Empty, false, IdentifierViewModel.AllIdentifierType);
         _ = vm.Accounts.Select(a => a.Account).Should().BeEquivalentTo(service.Accounts);

         vm.OnLanguageChanged();
         vm.OnThemeChanged();

         AppServices.Dialogs = null;
         _ = (await vm.AddAccountAsync()).Should().BeNull();
      }

      [TestMethod]
      /*
       * Moving an account while a filter hides others keeps the hidden ones in
       * the service, at their place; a list out of step with the service
       * moves nothing.
      */
      public void Case09_MoveAccount_UnderAFilter_KeepsTheHiddenAccounts()
      {
         IService service = _user.AddService("Filtered");
         IAccount alpha = service.AddAccount("Alpha", UnitTestsHelper.Ids("alpha@test"), "a");
         IAccount beta = service.AddAccount("Beta", UnitTestsHelper.Ids("beta@test"), "b");
         IAccount gamma = service.AddAccount("Gamma", UnitTestsHelper.Ids("gamma@test"), "c");
         alpha.Notes = "pinned";
         gamma.Notes = "pinned";
         using ServiceViewModel vm = new(service);
         vm.ApplyFilters(string.Empty, "pinned", false, IdentifierViewModel.AllIdentifierType);
         _ = vm.Accounts.Select(a => a.Account).Should().Equal(alpha, gamma);

         _ = vm.MoveAccount(1, 0).Should().BeTrue();

         _ = vm.Accounts.Select(a => a.Account).Should().Equal(gamma, alpha);
         _ = service.Accounts.Should().Equal(gamma, beta, alpha);

         _ = vm.MoveAccount(5, 0).Should().BeFalse("the old index is out of the list");
         _ = vm.MoveAccount(-1, 0).Should().BeFalse();

         // An account deleted behind the view model: the list no longer matches.
         service.DeleteAccount(alpha);
         _ = vm.MoveAccount(0, 1).Should().BeFalse();
         _ = service.Accounts.Should().Equal(gamma, beta);
         _ = vm.Accounts.Select(a => a.Account).Should().Equal(gamma, alpha);
      }

      [TestMethod]
      /*
       * The reminder delay stays within its bounds: a value above the bound takes
       * the bound, a negative one turns the reminder off. When the bound leaves
       * the stored value as it was, the property is still raised so the view
       * shows the bound rather than what was typed.
      */
      public void Case10_RemindPasswordUpdateDelay_StaysWithinBounds()
      {
         IService service = _user.AddService("Bounds");
         IAccount account = service.AddAccount("Work", UnitTestsHelper.Ids("bounds@test"), "pw-1");

         using AccountViewModel vm = new(account);
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         vm.RemindPasswordUpdateDelay = IAccount.MaxPasswordUpdateReminderDelay + 1;
         _ = account.PasswordUpdateReminderDelay.Should().Be(IAccount.MaxPasswordUpdateReminderDelay);
         _ = vm.RemindPasswordUpdate.Should().BeTrue();

         changed.Clear();
         vm.RemindPasswordUpdateDelay = int.MaxValue;
         _ = account.PasswordUpdateReminderDelay.Should().Be(IAccount.MaxPasswordUpdateReminderDelay);
         _ = changed.Should().Contain(nameof(vm.RemindPasswordUpdateDelay));

         vm.RemindPasswordUpdateDelay = -4;
         _ = account.PasswordUpdateReminderDelay.Should().Be(0);
         _ = vm.RemindPasswordUpdate.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The type picked in the identifier picker is the one the row keeps, and
       * the vault saves, even when the detection on the new value finds another
       * one. A blank row opens the picker on All; a row with a value opens it on
       * its own type, and left on that type, the picker keeps the detection.
      */
      public async Task Case11_IdentifierPicker_ThePickedTypeWinsOverDetection()
      {
         IAccount account = _user.AddService("Picker").AddAccount("Me", UnitTestsHelper.Ids("alice"), "pw");
         using AccountViewModel vm = new(account);
         vm.LoadIdentifiers();
         Dictionary<Type, object?> results = ViewModelTestServices.Dialogs.ViewResults;

         // Add: a phone number without a country code, an e-mail type for a
         // plain value, a username for an e-mail.
         results[typeof(InsertIdentifierRequest)] = new Identifier(IdentifierType.PhoneNumber, "0612345678");
         await ((AsyncRelayCommand)vm.AddIdentifierCommand).ExecuteAsync(null);
         results[typeof(InsertIdentifierRequest)] = new Identifier(IdentifierType.Email, "bob");
         await ((AsyncRelayCommand)vm.AddIdentifierCommand).ExecuteAsync(null);
         results[typeof(InsertIdentifierRequest)] = new Identifier(IdentifierType.Username, "carol@test.com");
         await ((AsyncRelayCommand)vm.AddIdentifierCommand).ExecuteAsync(null);

         _ = vm.Identifiers.Select(i => i.Type).Should().Equal(
            IdentifierType.Username,
            IdentifierType.PhoneNumber,
            IdentifierType.Email,
            IdentifierType.Username);
         _ = ViewModelTestServices.Dialogs.ShownRequests.OfType<InsertIdentifierRequest>()
            .Should().OnlyContain(r => r.Current == null, "a blank row opens the picker on All");

         // Edit "alice": left on Username, the picker keeps the detected Email.
         results[typeof(InsertIdentifierRequest)] = new Identifier(IdentifierType.Username, "alice@test.com");
         await AccountViewModel.EditIdentifierAsync(vm.Identifiers[0]);
         _ = ViewModelTestServices.Dialogs.ShownRequests.OfType<InsertIdentifierRequest>().Last().Current
            .Should().Be(new Identifier(IdentifierType.Username, "alice"));
         _ = vm.Identifiers[0].Type.Should().Be(IdentifierType.Email);

         // Then a type changed in the picker wins over the detection.
         results[typeof(InsertIdentifierRequest)] = new Identifier(IdentifierType.PhoneNumber, "0611111111");
         await AccountViewModel.EditIdentifierAsync(vm.Identifiers[0]);

         _ = account.Identifiers.Should().Equal(
            new Identifier(IdentifierType.PhoneNumber, "0611111111"),
            new Identifier(IdentifierType.PhoneNumber, "0612345678"),
            new Identifier(IdentifierType.Email, "bob"),
            new Identifier(IdentifierType.Username, "carol@test.com"));
      }

      private sealed class RecordingLauncher : ILauncher
      {
         public List<Uri> Opened { get; } = [];

         public Task OpenUriAsync(Uri uri, CancellationToken cancellationToken = default)
         {
            Opened.Add(uri);
            return Task.CompletedTask;
         }
      }
   }
}
