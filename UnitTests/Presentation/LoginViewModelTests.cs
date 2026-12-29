using FluentAssertions;
using System.Runtime.CompilerServices;
using System.Text.Json;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class LoginViewModelTests
   {
      private const string CONFLICT_LABEL = "(conflict 2026-12-23 12-00-00).pku";

      [TestInitialize]
      public void Initialize() => _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);

      [TestCleanup]
      public void Cleanup() => AppServices.Reset();

      [TestMethod]
      /*
       * Without a picked vault, the username resolves to {hash}.pku in the
       * default directory; a missing file is reported and nothing is opened.
      */
      public async Task Case01_DefaultDirectory_MissingVault_ReportsAndStaysClosed()
      {
         UnitTestsHelper.ClearTestEnvironment();
         _configureHost(UnitTestsHelper.ComputeTestDirectory());
         LoginViewModel viewModel = new();

         await viewModel.SubmitUsernameAsync("   ");
         _ = viewModel.StatusMessage.Should().BeEmpty();

         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(Strings.Format(
            nameof(Strings.Login_NoVaultForUsername),
            UnitTestsHelper.ComputeTestDirectory(),
            Strings.Login_OpenVault));

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Username then ordered passkeys from the default directory: LoggedIn is
       * raised on the last passkey, and closing the database raises SessionEnded
       * and clears the session state.
      */
      public async Task Case02_DefaultDirectory_ProgressiveLogin_ThenSessionEnded()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         UnitTestsHelper.CreateTestDatabase(passkeys).Close();
         _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory());

         LoginViewModel viewModel = new();
         int loggedIn = 0;
         LogoutEventArgs? ended = null;
         viewModel.LoggedIn += (_, _) => loggedIn++;
         viewModel.SessionEnded += (_, e) => ended = e;

         await viewModel.SubmitUsernameAsync($"  {UnitTestsHelper.GetUsername()}  ");
         _ = viewModel.DatabaseOpened.Should().BeTrue();
         _ = viewModel.CredentialsLabel.Should().Be(Strings.Label_Password);
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_EnterPasskeys);

         for (int i = 0; i < passkeys.Length - 1; i++)
         {
            _ = (await _submitAsync(viewModel, passkeys[i])).Should().BeFalse();
         }

         _ = (await _submitAsync(viewModel, passkeys[^1])).Should().BeTrue();
         _ = loggedIn.Should().Be(1);
         _ = viewModel.IsLoggedIn.Should().BeTrue();
         _ = viewModel.User.Should().NotBeNull();

         viewModel.Database!.Close();

         _ = ended.Should().NotBeNull();
         _ = ended!.LoginTimeoutReached.Should().BeFalse();
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.IsLoggedIn.Should().BeFalse();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An explicitly picked vault wins over the default directory, which here
       * does not contain the vault at all.
      */
      public async Task Case03_PickedVault_WinsOverDefaultDirectory()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         UnitTestsHelper.CreateTestDatabase(passkeys).Close();
         string emptyDirectory = Path.Join(UnitTestsHelper.ComputeTestDirectory(), "empty");
         _ = Directory.CreateDirectory(emptyDirectory);
         _configureHost(emptyDirectory);

         LoginViewModel viewModel = new();
         viewModel.SelectVault(Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFilePath()), "test.pku");
         _ = viewModel.HasSelectedVault.Should().BeTrue();
         _ = viewModel.SelectedVaultName.Should().Be("test.pku");

         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(viewModel, passkey);
         }

         _ = viewModel.IsLoggedIn.Should().BeTrue();

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A wrong passkey is not reported as such (no rollback) and does not log
       * in. Reset closes the half-open session, forgets the picked vault and
       * releases the file so the same vault can be opened again.
      */
      public async Task Case04_WrongPasskey_ThenReset_ReleasesVault()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         UnitTestsHelper.CreateTestDatabase(passkeys).Close();
         _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory());
         string username = UnitTestsHelper.GetUsername();

         LoginViewModel viewModel = new();
         viewModel.SelectVault(UnitTestsHelper.ComputeDatabaseFilePath(), "picked.pku");
         await viewModel.SubmitUsernameAsync(username);

         _ = (await _submitAsync(viewModel, UnitTestsHelper.GetRandomString())).Should().BeFalse();
         _ = viewModel.IsLoggedIn.Should().BeFalse();
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         viewModel.Reset();
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.HasSelectedVault.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().BeEmpty();

         await viewModel.SubmitUsernameAsync(username);
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      [DataRow((int)DialogResult.Yes, true, false)]
      [DataRow((int)DialogResult.No, false, false)]
      [DataRow((int)DialogResult.Cancel, true, true)]
      /*
       * Unsaved edits from a previous session raise AutoSaveDetected during
       * login. The answer maps to Yes = merge and save, No = discard,
       * Cancel = merge without saving (still pending).
      */
      public async Task Case05_AutoSavePrompt_MapsAnswerToMergeBehavior(int answerValue, bool merged, bool stillPending)
      {
         DialogResult answer = (DialogResult)answerValue;
         string testName = $"{nameof(Case05_AutoSavePrompt_MapsAnswerToMergeBehavior)}_{answer}";
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();

         IDatabase previous = UnitTestsHelper.CreateTestDatabase(passkeys, testName);
         _ = previous.User!.AddService("PendingService");
         previous.Close();

         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));
         dialogs.ConfirmAnswer = answer;

         LoginViewModel viewModel = new();
         await viewModel.SubmitUsernameAsync(testName);
         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(viewModel, passkey);
         }

         _ = viewModel.IsLoggedIn.Should().BeTrue();
         _ = dialogs.ConfirmCount.Should().Be(1);
         _ = viewModel.User!.Services.Any(s => s.ServiceName == "PendingService").Should().Be(merged);
         _ = viewModel.User.HasChanged().Should().Be(stillPending);

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * Usernames resolve against the default database directory configured in
       * the app settings, not the host's built-in folder.
      */
      public async Task Case06_ConfiguredDirectory_WinsOverHostDefault()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         UnitTestsHelper.CreateTestDatabase(passkeys).Close();
         string hostDefault = Path.Join(UnitTestsHelper.ComputeTestDirectory(), "host-default");
         _ = Directory.CreateDirectory(hostDefault);
         _configureHost(hostDefault);
         AppServices.Settings = new JsonAppSettingsStore(AppServices.Paths!);
         AppServices.Settings.Current.DefaultDatabaseDirectory = UnitTestsHelper.ComputeDatabaseFileDirectory();

         _ = AppServices.DefaultVaultDirectory.Should().Be(UnitTestsHelper.ComputeDatabaseFileDirectory());

         LoginViewModel viewModel = new();
         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         viewModel.Reset();
         AppServices.Settings.Current.DefaultDatabaseDirectory = " ";
         _ = AppServices.DefaultVaultDirectory.Should().Be(hostDefault);

         // A phone has no folder of its own: nothing until the user picks one.
         AppServices.Paths = new FakeAppPaths(string.Empty);
         _ = AppServices.DefaultVaultDirectory.Should().BeNull();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Once the vault is open, the idle countdown shows in the title and, at
       * zero, closes the half-open session and asks the host to clear its field.
       * A tick queued before the reset is ignored.
      */
      public async Task Case07_IdleTimeout_CountsDownInTitle_ThenResetsHalfOpenLogin()
      {
         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray()).Close();
         _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory());
         FakeTimerFactory timers = _configureIdleTimeout(seconds: 2);

         using LoginViewModel viewModel = new();
         FakeTimer timer = timers.Last!;
         int cleared = 0;
         viewModel.IdleTimeoutElapsed += (_, _) => cleared++;
         _ = viewModel.Title.Should().Be(AppServices.Info.Title);

         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());
         _ = viewModel.DatabaseOpened.Should().BeTrue();
         _ = timer.IsRunning.Should().BeTrue();
         _ = timer.Interval.Should().Be(TimeSpan.FromSeconds(1));
         _ = viewModel.Title.Should().Be(AppServices.Info.Title + Strings.Format(nameof(Strings.Title_IdleResetCredentialTimeout), 2));

         timer.Fire();
         _ = viewModel.Title.Should().Be(AppServices.Info.Title + Strings.Format(nameof(Strings.Title_IdleResetCredentialTimeout), 1));

         timer.Fire();
         timer.Fire();
         _ = cleared.Should().Be(1);
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = timer.IsRunning.Should().BeFalse();
         _ = viewModel.Title.Should().Be(AppServices.Info.Title);

         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());
         _ = viewModel.DatabaseOpened.Should().BeTrue("the reset released the vault");

         viewModel.Reset();
         viewModel.Dispose();
         _ = timer.IsDisposed.Should().BeTrue();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Typing restarts the countdown; an emptied field only does so while a
       * vault is half-open. A zero timeout disables it.
      */
      public void Case08_CredentialInput_RestartsCountdown_UnlessDisabled()
      {
         _configureHost(UnitTestsHelper.ComputeTestDirectory());
         FakeTimerFactory timers = _configureIdleTimeout(seconds: 5);
         using LoginViewModel viewModel = new();
         FakeTimer timer = timers.Last!;

         viewModel.NotifyCredentialInput(hasText: false);
         _ = timer.IsRunning.Should().BeFalse();

         viewModel.NotifyCredentialInput(hasText: true);
         _ = timer.IsRunning.Should().BeTrue();
         timer.Fire();
         viewModel.NotifyCredentialInput(hasText: true);
         _ = viewModel.Title.Should().EndWith(Strings.Format(nameof(Strings.Title_IdleResetCredentialTimeout), 5));

         viewModel.Reset();
         _ = timer.IsRunning.Should().BeFalse();

         AppServices.Settings!.Current.LoginIdleTimeoutSeconds = 0;
         viewModel.NotifyCredentialInput(hasText: true);
         _ = timer.IsRunning.Should().BeFalse();
         _ = viewModel.Title.Should().Be(AppServices.Info.Title);
      }

      [TestMethod]
      /*
       * New user, app settings and the generator open their views from the login
       * screen, but not while a vault is half-open (same rule as the WPF menus).
      */
      public async Task Case09_Menus_ShowViews_ButNotDuringThePasskeyPrompt()
      {
         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray()).Close();
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory());
         FakeTimerFactory timers = _configureIdleTimeout(seconds: 5);
         LoginViewModel viewModel = new();
         FakeTimer timer = timers.Last!;

         _ = viewModel.MenusEnabled.Should().BeTrue();
         viewModel.NotifyCredentialInput(hasText: true);
         await viewModel.NewUserCommand.ExecuteAsync(null);
         _ = timer.IsRunning.Should().BeFalse("a dialog pauses the idle reset");
         await viewModel.AppSettingsCommand.ExecuteAsync(null);
         await viewModel.GeneratePasswordCommand.ExecuteAsync(null);
         _ = dialogs.ShownRequests.Select(r => r.GetType()).Should().Equal(
            typeof(UserSettingsRequest),
            typeof(AppSettingsRequest),
            typeof(GeneratePasswordRequest));

         List<string?> changed = [];
         viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());

         _ = changed.Should().Contain(nameof(LoginViewModel.MenusEnabled));
         _ = viewModel.MenusEnabled.Should().BeFalse();
         _ = viewModel.NewUserCommand.CanExecute(null).Should().BeFalse();
         _ = viewModel.AppSettingsCommand.CanExecute(null).Should().BeFalse();
         _ = viewModel.GeneratePasswordCommand.CanExecute(null).Should().BeFalse();

         viewModel.Reset();
         _ = viewModel.MenusEnabled.Should().BeTrue();
         _ = viewModel.NewUserCommand.CanExecute(null).Should().BeTrue();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Launch arguments [vault.pku] [username] select the vault and submit the
       * username. Anything but an existing local .pku file is ignored.
      */
      public async Task Case10_CommandLine_SelectsVaultAndSubmitsUsername()
      {
         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray()).Close();
         string emptyDirectory = Path.Join(UnitTestsHelper.ComputeTestDirectory(), "empty");
         _ = Directory.CreateDirectory(emptyDirectory);
         _configureHost(emptyDirectory);
         string vault = Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFilePath());
         string notes = Path.Join(emptyDirectory, "notes.txt");
         File.WriteAllText(notes, "not a vault");

         (string? noVault, string? noUsername) = LoginCommandLine.Parse(["exe"]);
         _ = noVault.Should().BeNull();
         _ = noUsername.Should().BeNull();
         _ = LoginCommandLine.Parse(["exe", notes]).VaultPath.Should().BeNull();
         _ = LoginCommandLine.Parse(["exe", Path.Join(emptyDirectory, "missing.pku")]).VaultPath.Should().BeNull();
         _ = LoginCommandLine.Parse(["exe", @"\\server\share\vault.pku"]).VaultPath.Should().BeNull();
         _ = LoginCommandLine.Parse(["exe", vault, "bob"]).Should().Be((vault, "bob"));

         LoginViewModel viewModel = new();
         await viewModel.ApplyCommandLineAsync(["exe", vault, UnitTestsHelper.GetUsername()]);

         _ = viewModel.SelectedVaultName.Should().Be(Path.GetFileName(vault));
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Open picks a vault through the dialog service and selects it, which
       * resets the credentials first; a cancelled picker changes nothing.
      */
      public async Task Case11_OpenVaultCommand_SelectsPickedVault_CancelKeepsState()
      {
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeTestDirectory());
         using LoginViewModel viewModel = new();
         int resets = 0;
         viewModel.CredentialsReset += (_, _) => resets++;

         await viewModel.OpenVaultCommand.ExecuteAsync(null);
         _ = viewModel.HasSelectedVault.Should().BeFalse();
         _ = resets.Should().Be(0);

         string vault = Path.Join(UnitTestsHelper.ComputeTestDirectory(), "picked.pku");
         dialogs.OpenFileAnswer = vault;
         await viewModel.OpenVaultCommand.ExecuteAsync(null);

         _ = viewModel.SelectedVaultName.Should().Be("picked.pku");
         _ = viewModel.DatabaseLabel.Should().Be(Strings.Format(nameof(Strings.Msg_DatabaseLabel), "picked.pku"));
         _ = resets.Should().Be(1);
      }

      [TestMethod]
      /*
       * Each failure shown in StatusMessage is also raised through
       * ErrorReported, for hosts that report failures in a dialog.
      */
      public async Task Case12_Failures_RaiseErrorReported()
      {
         UnitTestsHelper.ClearTestEnvironment();
         _configureHost(UnitTestsHelper.ComputeTestDirectory());
         using LoginViewModel viewModel = new();
         List<LoginErrorEventArgs> errors = [];
         viewModel.ErrorReported += (_, e) => errors.Add(e);

         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());
         _ = errors.Should().ContainSingle();
         _ = errors[0].Title.Should().Be(Strings.Title_Error);
         _ = errors[0].Message.Should().Be(viewModel.StatusMessage);

         AppServices.Clipboard = null;
         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());

         _ = errors.Should().HaveCount(2);
         _ = errors[1].Message.Should().Be(Strings.Login_HostNotConfigured);
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_HostNotConfigured);

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The database label names the half-open vault (default directory or
       * picked), falls back to "no database" on reset, and follows the language.
      */
      public async Task Case13_DatabaseLabel_FollowsVault_AndLanguage()
      {
         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray()).Close();
         _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory());
         using LoginViewModel viewModel = new();
         _ = viewModel.Should().BeAssignableTo<ILanguageRefreshable>();
         _ = viewModel.DatabaseLabel.Should().Be(Strings.Msg_NoDatabaseLoaded);

         await viewModel.SubmitUsernameAsync(UnitTestsHelper.GetUsername());
         string fileName = Path.GetFileName(UnitTestsHelper.ComputeDatabaseFilePath());
         _ = viewModel.VaultFileName.Should().Be(fileName);
         _ = viewModel.DatabaseLabel.Should().Be(Strings.Format(nameof(Strings.Msg_DatabaseLabel), fileName));

         viewModel.Reset();
         _ = viewModel.VaultFileName.Should().BeEmpty();

         List<string?> changed = [];
         viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
         ((ILanguageRefreshable)viewModel).OnLanguageChanged();
         _ = changed.Should().Contain(nameof(LoginViewModel.DatabaseLabel));

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A host that closes while the vault is opening, or during the last
       * passkey, gets neither a half-open vault nor a session: the vault is
       * closed and released.
      */
      public async Task Case14_DisposedDuringOpenOrLogin_ClosesTheVault()
      {
         string testName = nameof(Case14_DisposedDuringOpenOrLogin_ClosesTheVault);
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase previous = UnitTestsHelper.CreateTestDatabase(passkeys, testName);
         _ = previous.User!.AddService("PendingService");
         previous.Close();
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));

         LoginViewModel opening = new();
         AppServices.VaultSources = new InterruptingVaultSourceFactory(opening.Dispose);
         await opening.SubmitUsernameAsync(testName);
         _ = opening.DatabaseOpened.Should().BeFalse();

         AppServices.VaultSources = new PathVaultSourceFactory();
         LoginViewModel loggingIn = new();
         int loggedIn = 0;
         loggingIn.LoggedIn += (_, _) => loggedIn++;
         await loggingIn.SubmitUsernameAsync(testName);
         _ = loggingIn.DatabaseOpened.Should().BeTrue("the first attempt released the vault");

         dialogs.Confirming = loggingIn.Dispose;
         bool result = false;
         foreach (string passkey in passkeys)
         {
            result = await _submitAsync(loggingIn, passkey);
         }

         _ = result.Should().BeFalse();
         _ = loggedIn.Should().Be(0);
         _ = loggingIn.IsLoggedIn.Should().BeFalse();
         _ = AppServices.Session.Database.Should().BeNull();

         dialogs.Confirming = null;
         using LoginViewModel again = new();
         await again.SubmitUsernameAsync(testName);
         _ = again.DatabaseOpened.Should().BeTrue("the disposed login closed the vault");

         again.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * A reset requested while the vault is opening, or during the last
       * passkey, waits for Core to return, then closes the vault and clears
       * the credentials instead of racing the open or the login.
      */
      public async Task Case15_ResetDuringOpenOrLogin_RunsOnceTheCallReturns()
      {
         string testName = nameof(Case15_ResetDuringOpenOrLogin_RunsOnceTheCallReturns);
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase previous = UnitTestsHelper.CreateTestDatabase(passkeys, testName);
         _ = previous.User!.AddService("PendingService");
         previous.Close();
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));

         using LoginViewModel opening = new();
         int resets = 0;
         opening.CredentialsReset += (_, _) => resets++;
         AppServices.VaultSources = new InterruptingVaultSourceFactory(opening.Reset);
         await opening.SubmitUsernameAsync(testName);
         _ = opening.DatabaseOpened.Should().BeFalse();
         _ = opening.IsBusy.Should().BeFalse();
         _ = resets.Should().Be(1);

         AppServices.VaultSources = new PathVaultSourceFactory();
         using LoginViewModel loggingIn = new();
         int loggedIn = 0;
         loggingIn.LoggedIn += (_, _) => loggedIn++;
         await loggingIn.SubmitUsernameAsync(testName);
         _ = loggingIn.DatabaseOpened.Should().BeTrue("the reset open released the vault");

         dialogs.Confirming = loggingIn.Reset;
         bool result = false;
         foreach (string passkey in passkeys)
         {
            result = await _submitAsync(loggingIn, passkey);
         }

         _ = result.Should().BeFalse();
         _ = loggedIn.Should().Be(0);
         _ = loggingIn.IsLoggedIn.Should().BeFalse();
         _ = loggingIn.DatabaseOpened.Should().BeFalse();
         _ = AppServices.Session.Database.Should().BeNull();

         dialogs.Confirming = null;
         using LoginViewModel again = new();
         await again.SubmitUsernameAsync(testName);
         _ = again.DatabaseOpened.Should().BeTrue("the reset login closed the vault");

         again.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * Each passkey is read from the control once, and the control is already
       * empty while Core checks it: here during the autosave prompt, which
       * LoginAsync raises on the last passkey. A wrong passkey is cleared too.
      */
      public async Task Case16_Passkey_IsReadOnce_AndClearedBeforeTheLoginRuns()
      {
         string testName = nameof(Case16_Passkey_IsReadOnce_AndClearedBeforeTheLoginRuns);
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase previous = UnitTestsHelper.CreateTestDatabase(passkeys, testName);
         _ = previous.User!.AddService("PendingService");
         previous.Close();
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));

         using LoginViewModel viewModel = new();
         await viewModel.SubmitUsernameAsync(testName);

         FakeSecretInput wrong = new() { Value = UnitTestsHelper.GetRandomString() };
         _ = (await viewModel.SubmitPasskeyAsync(wrong)).Should().BeFalse();
         _ = wrong.Value.Should().BeEmpty();
         _ = wrong.ReadCount.Should().Be(1);
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_NextPasskey);

         viewModel.Reset();
         await viewModel.SubmitUsernameAsync(testName);

         FakeSecretInput input = new();
         string? valueDuringLogin = null;
         dialogs.Confirming = () => valueDuringLogin = input.Value;
         bool loggedIn = false;
         foreach (string passkey in passkeys)
         {
            input.Value = passkey;
            loggedIn = await viewModel.SubmitPasskeyAsync(input);
            _ = input.Value.Should().BeEmpty();
         }

         _ = loggedIn.Should().BeTrue();
         _ = valueDuringLogin.Should().BeEmpty("the control is cleared before Core runs");
         _ = input.ReadCount.Should().Be(passkeys.Length);
         _ = input.ClearCount.Should().Be(passkeys.Length);
         _ = input.WriteCount.Should().Be(0);

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * A passkey that cannot be used (no vault open, empty, already logged in,
       * unreadable) is still cleared. While a call runs, the control is left alone: what it
       * holds belongs to the next submit.
      */
      public async Task Case17_UnusablePasskey_IsCleared_ButNotWhileBusy()
      {
         string testName = nameof(Case17_UnusablePasskey_IsCleared_ButNotWhileBusy);
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         UnitTestsHelper.CreateTestDatabase(passkeys, testName).Close();
         _ = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));

         using LoginViewModel viewModel = new();
         Func<Task> withoutInput = () => viewModel.SubmitPasskeyAsync(null!);
         _ = await withoutInput.Should().ThrowAsync<ArgumentNullException>();

         FakeSecretInput input = new() { Value = "no vault yet" };
         _ = (await viewModel.SubmitPasskeyAsync(input)).Should().BeFalse();
         _ = input.Value.Should().BeEmpty();
         _ = viewModel.StatusMessage.Should().BeEmpty();

         FakeSecretInput whileBusy = new() { Value = "typed early" };
         Task<bool>? early = null;
         AppServices.VaultSources = new InterruptingVaultSourceFactory(() => early = viewModel.SubmitPasskeyAsync(whileBusy));
         await viewModel.SubmitUsernameAsync(testName);

         _ = (await early!).Should().BeFalse();
         _ = whileBusy.Value.Should().Be("typed early");
         _ = whileBusy.ReadCount.Should().Be(0);
         _ = whileBusy.ClearCount.Should().Be(0);
         _ = viewModel.DatabaseOpened.Should().BeTrue();

         _ = (await viewModel.SubmitPasskeyAsync(new FakeSecretInput())).Should().BeFalse("an empty passkey is not a layer");
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_EnterPasskeys);

         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(viewModel, passkey);
         }

         _ = viewModel.IsLoggedIn.Should().BeTrue();
         input.Value = "one too many";
         _ = (await viewModel.SubmitPasskeyAsync(input)).Should().BeFalse();
         _ = input.Value.Should().BeEmpty();

         input.Value = "unreadable";
         input.OnRead = static () => throw new InvalidOperationException("read");
         Func<Task> unreadable = () => viewModel.SubmitPasskeyAsync(input);
         _ = await unreadable.Should().ThrowAsync<InvalidOperationException>();
         _ = input.Value.Should().BeEmpty();

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The user leaves (the host closes, or resets the login) while the last
       * passkey is checked, and the vault holds an autosave: nobody is left to
       * answer, so no prompt shows. The vault closes once the login returns, and the
       * autosave waits for the next one.
      */
      public async Task Case18_LeavingDuringTheLogin_ShowsNoAutoSavePrompt(bool disposed)
      {
         string testName = $"{nameof(Case18_LeavingDuringTheLogin_ShowsNoAutoSavePrompt)}_{disposed}";
         string[] passkeys = _createVaultWithAutoSave(testName);
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));
         InlineUiDispatcher ui = (InlineUiDispatcher)AppServices.Ui!;

         using LoginViewModel leaving = new();
         await leaving.SubmitUsernameAsync(testName);
         ui.Sending = disposed ? leaving.Dispose : leaving.Reset;
         bool loggedIn = false;
         foreach (string passkey in passkeys)
         {
            loggedIn = await _submitAsync(leaving, passkey);
         }

         _ = loggedIn.Should().BeFalse();
         _ = dialogs.ConfirmCount.Should().Be(0);
         _ = AppServices.Session.Database.Should().BeNull();

         ui.Sending = null;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         using LoginViewModel next = new();
         await next.SubmitUsernameAsync(testName);
         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(next, passkey);
         }

         _ = next.IsLoggedIn.Should().BeTrue("the vault was closed");
         _ = dialogs.ConfirmCount.Should().Be(1, "the autosave waited for this login");
         _ = next.User!.Services.Any(s => s.ServiceName == "PendingService").Should().BeTrue();

         next.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * A login fails in a way nobody planned for once Core unlocked the vault
       * (here, its autosave prompt cannot be shown): nothing stays open, and the
       * failure is logged, then still thrown.
      */
      public async Task Case19_UnexpectedLoginFailure_ClosesTheVault()
      {
         string testName = nameof(Case19_UnexpectedLoginFailure_ClosesTheVault);
         string[] passkeys = _createVaultWithAutoSave(testName);
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));
         RecordingLog log = new();
         AppServices.Log = log;
         dialogs.Confirming = static () => throw new NotSupportedException("prompt");

         using LoginViewModel viewModel = new();
         int resets = 0;
         viewModel.CredentialsReset += (_, _) => resets++;
         await viewModel.SubmitUsernameAsync(testName);
         IDatabase database = viewModel.Database!;
         foreach (string passkey in passkeys[..^1])
         {
            _ = await _submitAsync(viewModel, passkey);
         }

         Func<Task> last = () => _submitAsync(viewModel, passkeys[^1]);

         _ = await last.Should().ThrowAsync<NotSupportedException>().WithMessage("prompt");
         _ = log.Messages.Should().ContainSingle(m => m.StartsWith("WARN Login failed: NotSupportedException", StringComparison.Ordinal));
         _ = database.User.Should().BeNull();
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = resets.Should().Be(1);

         await viewModel.SubmitUsernameAsync(testName);
         _ = viewModel.DatabaseOpened.Should().BeTrue("the failed login released the vault");

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * A reset that does not end the session cleanly still closes the vault and
       * asks the host to empty its credential boxes.
      */
      public async Task Case20_ResetFails_StillClearsTheCredentials()
      {
         string testName = nameof(Case20_ResetFails_StillClearsTheCredentials);
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         UnitTestsHelper.CreateTestDatabase(passkeys, testName).Close();
         _ = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));
         FakeClipboardService clipboard = (FakeClipboardService)AppServices.Clipboard!;

         using LoginViewModel viewModel = new();
         int resets = 0;
         viewModel.CredentialsReset += (_, _) => resets++;
         await viewModel.SubmitUsernameAsync(testName);
         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(viewModel, passkey);
         }

         IDatabase database = viewModel.Database!;
         clipboard.Clearing = static () => throw new InvalidOperationException("clipboard");
         Action reset = viewModel.Reset;

         _ = reset.Should().Throw<InvalidOperationException>().WithMessage("clipboard");
         _ = resets.Should().Be(1);
         _ = database.User.Should().BeNull();
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = AppServices.Session.Database.Should().BeNull();

         clipboard.Clearing = null;
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * A vault picked in a folder of the user: it opens in a private copy, and each save
       * goes back to the folder. Once logged out, nothing of it stays in the app.
       */
      public async Task Case21_FolderHost_OpensThePickedVault_AndSendsItsChanges()
      {
         using FolderHost host = _configureFolderHost(out string[] passkeys);
         byte[] before = host.Folders.Peek(FolderHost.Vault)!;
         using LoginViewModel viewModel = new();

         await _openFromFolderAsync(viewModel, host);
         _ = viewModel.DatabaseOpened.Should().BeTrue();
         _ = viewModel.VaultFileName.Should().Be(FolderHost.Vault);
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_EnterPasskeys);
         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(viewModel, passkey);
         }

         _ = viewModel.User!.AddService("New");
         viewModel.Database!.Save();
         viewModel.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();

         _ = SpinWait.SpinUntil(() => viewModel.StatusMessage.Length == 0, TimeSpan.FromSeconds(30)).Should().BeTrue("nothing went wrong");
         _ = VaultFingerprint.TryRead(host.Folders.Peek(FolderHost.Vault)!)!.Edits.Should().NotBe(VaultFingerprint.TryRead(before)!.Edits);
         _ = host.Folders.NamesIn().Should().Equal(FolderHost.Vault);
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The app was stopped before the folder had the last changes. The login sends them,
       * and tells what became of them: in the vault that opens, or in a conflict copy when
       * another device changed the vault since.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case22_FolderHost_TellsWhatBecameOfAnInterruptedSession(bool isChangedElsewhere)
      {
         using FolderHost host = _configureFolderHost(out _);
         byte[] vault = host.Folders.Peek(FolderHost.Vault)!;
         host.Folders.Put(FolderHost.Vault, TestVault.Build("before"));
         await host.LeaveUnsentAsync(isChangedElsewhere ? TestVault.Build("unsent") : vault);
         if (isChangedElsewhere)
         {
            host.Folders.Put(FolderHost.Vault, vault);
         }

         using LoginViewModel viewModel = new();
         await _openFromFolderAsync(viewModel, host);

         string news = isChangedElsewhere
            ? Strings.Format(nameof(Strings.Login_StaleCopyKeptAsConflict), CONFLICT_LABEL)
            : Strings.Login_RecoveredLocalChanges;
         _ = viewModel.StatusMessage.Should().Be($"{news} {Strings.Login_EnterPasskeys}");
         _ = viewModel.DatabaseOpened.Should().BeTrue();
         viewModel.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();
      }

      [TestMethod]
      /*
       * The vault of the folder is damaged. When an interrupted session had left a complete
       * version of it, the user is told which file it is now in.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case23_FolderHost_DamagedVault_TellsWhereACompleteCopyIs(bool hasCopy)
      {
         using FolderHost host = _configureFolderHost(out _);
         if (hasCopy)
         {
            await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         }

         host.Folders.Put(FolderHost.Vault, TestVault.Build("damaged")[..40]);
         using LoginViewModel viewModel = new();
         await _openFromFolderAsync(viewModel, host);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(hasCopy
            ? Strings.Format(nameof(Strings.Login_WriteBackSourceDamaged), CONFLICT_LABEL)
            : Strings.Format(nameof(Strings.Login_OpenFailed), Strings.Error_InvalidVault));
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The app lost its access to the folder: the login says so, and what an interrupted
       * session had left stays on the device.
       */
      public async Task Case24_FolderHost_AccessLost_IsSaid_AndKeepsTheUnsentChanges()
      {
         using FolderHost host = _configureFolderHost(out _);
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         host.Folders.Revoked = true;
         using LoginViewModel viewModel = new();

         await _openFromFolderAsync(viewModel, host);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(Strings.Format(nameof(Strings.Login_OpenFailed), Strings.Error_FolderAccessLost));
         _ = host.State.PrivateEdits.Should().Equal("unsent");
      }

      [TestMethod]
      /*
       * The file of the folder is complete, but Core cannot open it: no private copy of it
       * stays, and the user can try again once the folder holds a good one.
       */
      public async Task Case25_FolderHost_VaultRefusedByCore_LeavesNothing_AndCanBeTriedAgain()
      {
         using FolderHost host = _configureFolderHost(out _);
         byte[] vault = host.Folders.Peek(FolderHost.Vault)!;
         host.Folders.Put(FolderHost.Vault, TestVault.Build("refused"));
         using LoginViewModel viewModel = new();

         await _openFromFolderAsync(viewModel, host);
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().Be(Strings.Format(nameof(Strings.Login_OpenFailed), Strings.Error_InvalidVault));
         _ = host.PrivateCopies.Should().BeEmpty();

         host.Folders.Put(FolderHost.Vault, vault);
         await _openFromFolderAsync(viewModel, host);
         _ = viewModel.DatabaseOpened.Should().BeTrue();
         viewModel.Reset();
      }

      [TestMethod]
      /*
       * The user logs out, then comes back while the folder is still receiving the last
       * changes: the vault opens after them, not beside them.
       */
      public async Task Case26_FolderHost_LoginDuringTheLastWrite_WaitsForIt()
      {
         using FolderHost host = _configureFolderHost(out string[] passkeys);
         using ManualResetEventSlim folderAnswers = new();
         using LoginViewModel viewModel = new();
         await _openFromFolderAsync(viewModel, host);
         _ = await _submitAsync(viewModel, passkeys[0]);
         _ = viewModel.User!.AddService("New");
         host.Folders.Gate = folderAnswers;
         viewModel.Database!.Save();
         viewModel.Reset();

         Task opening = _openFromFolderAsync(viewModel, host);
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromMilliseconds(100))).Should().BeFalse();
         _ = viewModel.IsBusy.Should().BeTrue();
         folderAnswers.Set();
         await opening;

         _ = viewModel.StatusMessage.Should().Be(Strings.Login_EnterPasskeys);
         _ = (await _submitAsync(viewModel, passkeys[0])).Should().BeTrue();
         _ = viewModel.User!.Services.Should().ContainSingle().Which.ServiceName.Should().Be("New");
         viewModel.Reset();
      }

      [TestMethod]
      /*
       * The changes of an interrupted session have just been put next to the vault, which
       * another device changed, when the folder stops answering. The user is told both: the
       * next opening finds nothing left to recover, so nothing would speak of that file.
       */
      public async Task Case27_FolderHost_OpeningThatFailsAfterAConflictCopy_TellsBoth()
      {
         using FolderHost host = _configureFolderHost(out _);
         byte[] vault = host.Folders.Peek(FolderHost.Vault)!;
         host.Folders.Put(FolderHost.Vault, TestVault.Build("before"));
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         host.Folders.Put(FolderHost.Vault, vault);
         using LoginViewModel viewModel = await _newLoginAsync();
         host.Folders.Once("GetDisplayName", () => host.Folders.Offline = true);

         await _openFromFolderAsync(viewModel, host);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         string failure = Strings.Format(nameof(Strings.Login_OpenFailed), Strings.Error_FolderUnreachable);
         string copy = Strings.Format(nameof(Strings.Login_ChangesInConflictCopy), CONFLICT_LABEL);
         _ = viewModel.StatusMessage.Should().Be($"{failure}. {copy}");
         _ = host.EditsIn($"vault {CONFLICT_LABEL}").Should().Be("unsent");

         host.Folders.Offline = false;
         await _openFromFolderAsync(viewModel, host);
         _ = viewModel.StatusMessage.Should().Be(Strings.Login_EnterPasskeys);
         viewModel.Reset();
      }

      [TestMethod]
      /*
       * The changes of an interrupted session were only on this device, and its storage
       * damaged them: the vault of the folder opens, and the login says that they are lost.
       * Those that the folder already had, in a conflict copy without its name yet, are not:
       * the login names that file too, even if an earlier opening failed after it was named.
       */
      [DataRow(false, false)]
      [DataRow(true, false)]
      [DataRow(true, true)]
      public async Task Case28_FolderHost_DamagedPrivateCopy_TellsThatItsChangesAreLost(bool hasConflictCopy, bool failsFirst)
      {
         using FolderHost host = _configureFolderHost(out _);
         byte[] vault = host.Folders.Peek(FolderHost.Vault)!;
         if (hasConflictCopy)
         {
            host.Folders.Put(FolderHost.Vault, TestVault.Build("before"));
         }

         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         if (hasConflictCopy)
         {
            host.Folders.Put(FolderHost.Vault, vault);
            host.Folders.Once("Rename", () => host.Folders.Offline = true);
            _ = await host.Vaults.GetUnsentAsync(send: true);
            host.Folders.Offline = false;
         }

         string copy = host.PrivateCopies.Should().ContainSingle().Subject.VaultPath;
         File.WriteAllBytes(copy, TestVault.Damage(File.ReadAllBytes(copy)));
         using LoginViewModel viewModel = await _newLoginAsync();
         if (failsFirst)
         {
            host.Folders.Once("GetDisplayName", () => host.Folders.Offline = true);
            await _openFromFolderAsync(viewModel, host);
            _ = viewModel.DatabaseOpened.Should().BeFalse();
            _ = viewModel.StatusMessage.Should().EndWith(Strings.Format(nameof(Strings.Login_ChangesInConflictCopy), CONFLICT_LABEL));
            host.Folders.Offline = false;
         }

         await _openFromFolderAsync(viewModel, host);

         string news = WriteBackText.Describe(VaultWriteBackResult.WorkingCopyDamaged, hasConflictCopy ? CONFLICT_LABEL : null);
         _ = viewModel.StatusMessage.Should().Be($"{news} {Strings.Login_EnterPasskeys}");
         _ = viewModel.DatabaseOpened.Should().BeTrue();
         _ = host.EditsIn($"vault {CONFLICT_LABEL}").Should().Be(hasConflictCopy ? "unsent" : null);
         viewModel.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();
      }

      [TestMethod]
      /*
       * The user leaves while the vault opens, and never sees that changes are lost: the
       * next opening tells it.
       */
      public async Task Case29_FolderHost_ResetDuringTheOpening_LeavesTheNewsToTheNextOne()
      {
         using FolderHost host = _configureFolderHost(out _);
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         string copy = host.PrivateCopies.Should().ContainSingle().Subject.VaultPath;
         File.WriteAllBytes(copy, TestVault.Damage(File.ReadAllBytes(copy)));
         using LoginViewModel viewModel = new();
         host.Folders.Once("Read", viewModel.Reset);

         await _openFromFolderAsync(viewModel, host);

         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = viewModel.SelectedVaultName.Should().BeEmpty("the reset ran");
         _ = viewModel.StatusMessage.Should().BeEmpty();
         _ = host.PrivateCopies.Should().ContainSingle().Which.VaultPath.Should().Be(copy);

         await _openFromFolderAsync(viewModel, host);

         _ = viewModel.DatabaseOpened.Should().BeTrue();
         _ = viewModel.StatusMessage.Should().Be($"{Strings.Login_WorkingCopyDamaged} {Strings.Login_EnterPasskeys}");
         viewModel.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * What the start of the app could not send is listed by the login, not told in its
       * status, which the next message replaces. The system can create the login's view
       * again: the new one lists it too.
       */
      public async Task Case30_FolderHost_UnsentAtTheStart_IsTold()
      {
         using FolderHost host = _configureFolderHost(out _);
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         host.Folders.Revoked = true;
         host.Vaults.SendUnsentAtStart();
         _ = await host.Vaults.StartReport!;
         using LoginViewModel viewModel = new();

         string expected = Strings.Format(nameof(Strings.Login_Unsent), InMemoryVaultFolders.FolderName, Strings.Error_FolderAccessLost);
         _ = viewModel.Unsent!.Items.Should().ContainSingle().Which.Text.Should().Be(expected);
         _ = viewModel.StatusMessage.Should().BeEmpty();
         viewModel.Reset();
         _ = viewModel.Unsent.HasItems.Should().BeTrue();
         _ = host.Vaults.StartReport.Should().BeNull();

         using LoginViewModel next = new();
         _ = SpinWait.SpinUntil(() => next.Unsent!.HasItems, TimeSpan.FromSeconds(30)).Should().BeTrue();
         _ = next.Unsent!.Items.Single().Text.Should().Be(expected);
      }

      [TestMethod]
      /*
       * A login that closes before the folder answered leaves the news to the next one, which
       * tells them once.
       */
      public async Task Case31_FolderHost_UnsentReport_WaitsForALoginThatIsThere()
      {
         using FolderHost host = _configureFolderHost(out _);
         await host.LeaveUnsentAsync(TestVault.Build("unsent"));
         host.RemoveElsewhere();
         using ManualResetEventSlim gate = new();
         host.Folders.Gate = gate;
         host.Vaults.SendUnsentAtStart();
         Task<UnsentReport> report = host.Vaults.StartReport!;
         new LoginViewModel().Dispose();
         gate.Set();
         _ = await report;
         _ = host.Vaults.StartReport.Should().NotBeNull();

         using LoginViewModel viewModel = new();

         _ = viewModel.Unsent!.News.Should().Be(Strings.Login_WriteBackRestored);
         _ = viewModel.StatusMessage.Should().BeEmpty();

         using LoginViewModel next = await _newLoginAsync();
         _ = next.Unsent!.HasNews.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The user leaves while the app asks about unsaved changes, with the vault unlocked: the
       * question is cancelled, an answer given by someone else later counts for nothing, and
       * the next login asks again.
       */
      [DataRow(DialogResult.Yes, false)]
      [DataRow(DialogResult.No, false)]
      [DataRow(DialogResult.No, true)]
      public async Task Case32_LeavingDuringTheAutoSavePrompt_KeepsTheChanges(object answer, bool disposed)
      {
         string testName = $"{nameof(Case32_LeavingDuringTheAutoSavePrompt_KeepsTheChanges)}_{answer}_{disposed}";
         string[] passkeys = _createVaultWithAutoSave(testName);
         FakeDialogService dialogs = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));
         using LoginViewModel leaving = new();
         await leaving.SubmitUsernameAsync(testName);
         dialogs.ConfirmAnswer = (DialogResult)answer;
         bool isCancelled = false;
         dialogs.Confirming = () =>
         {
            (disposed ? (Action)leaving.Dispose : leaving.Reset)();
            isCancelled = dialogs.LastConfirmToken.IsCancellationRequested;
         };

         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(leaving, passkey);
         }

         _ = isCancelled.Should().BeTrue();
         _ = AppServices.Session.Database.Should().BeNull();

         dialogs.Confirming = null;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         using LoginViewModel next = new();
         await next.SubmitUsernameAsync(testName);
         foreach (string passkey in passkeys)
         {
            _ = await _submitAsync(next, passkey);
         }

         _ = dialogs.ConfirmCount.Should().Be(2);
         _ = next.User!.Services.Any(static s => s.ServiceName == "PendingService").Should().BeTrue();

         next.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * The last write of a session ends in a conflict copy, which is told once. The user
       * leaves the app to look at it: the login still says it when they come back.
       */
      public async Task Case33_FolderHost_LastWriteNews_SurvivesADeparture()
      {
         using FolderHost host = _configureFolderHost(out string[] passkeys);
         FakeLifecycle lifecycle = new();
         AppServices.Background = new AppBackground(lifecycle);
         using LoginViewModel viewModel = new();
         await _openFromFolderAsync(viewModel, host);
         _ = await _submitAsync(viewModel, passkeys[0]);
         _ = viewModel.User!.AddService("New");
         viewModel.Database!.Save();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();
         _ = viewModel.User.AddService("Newer");
         host.OverwriteElsewhere("theirs");
         viewModel.Database.Save();
         viewModel.Reset();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();
         string told = viewModel.StatusMessage;
         _ = told.Should().Contain(CONFLICT_LABEL);

         lifecycle.Background();

         _ = viewModel.StatusMessage.Should().Be(told);
      }

      [TestMethod]
      /*
       * A damaged vault can fail in more ways than the one Core names, and one can be too
       * big for the memory of a phone. The login says that it cannot open it, instead of
       * staying on "Opening" or ending the app, and the vault is released. An entry that is
       * not JSON is one that Core names.
       */
      [DataRow(typeof(InvalidDataException), false)]
      [DataRow(typeof(JsonException), false)]
      [DataRow(typeof(OutOfMemoryException), false)]
      [DataRow(typeof(InvalidDataException), true)]
      [DataRow(typeof(JsonException), true)]
      [DataRow(typeof(OutOfMemoryException), true)]
      public async Task Case34_VaultThatCannotBeRead_IsTold(Type failure, bool isAtLogin)
      {
         string testName = $"{nameof(Case34_VaultThatCannotBeRead_IsTold)}_{failure.Name}_{isAtLogin}";
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         UnitTestsHelper.CreateTestDatabase(passkeys, testName).Close();
         _ = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));
         void fail() => throw (Exception)Activator.CreateInstance(failure)!;
         HookSerializationCenter serialization = new();
         AppServices.Serialization = serialization;
         if (isAtLogin)
         {
            serialization.Deserializing = type =>
            {
               if (type == typeof(User))
               {
                  fail();
               }
            };
         }
         else
         {
            AppServices.VaultSources = new InterruptingVaultSourceFactory(fail);
         }

         using LoginViewModel viewModel = new();
         List<string> errors = [];
         viewModel.ErrorReported += (_, e) => errors.Add(e.Message);

         await viewModel.SubmitUsernameAsync(testName);
         _ = viewModel.DatabaseOpened.Should().Be(isAtLogin);
         _ = (await _submitAsync(viewModel, passkeys[0])).Should().BeFalse();

         string told = isAtLogin && failure == typeof(JsonException)
            ? Strings.Msg_CorruptedDatabase
            : Strings.Format(
               isAtLogin ? nameof(Strings.Login_LoginFailed) : nameof(Strings.Login_OpenFailed),
               failure == typeof(OutOfMemoryException) ? Strings.Error_Unexpected : Strings.Error_InvalidVault);
         _ = viewModel.StatusMessage.Should().Be(told);
         _ = errors.Should().Equal(told);
         _ = viewModel.IsBusy.Should().BeFalse();
         _ = viewModel.DatabaseOpened.Should().BeFalse();

         serialization.Deserializing = null;
         AppServices.VaultSources = new PathVaultSourceFactory();
         await viewModel.SubmitUsernameAsync(testName);
         _ = (await _submitAsync(viewModel, passkeys[0])).Should().BeTrue();

         viewModel.Reset();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      [TestMethod]
      /*
       * Core closes the vault from its timer, and the clipboard fails as the session ends:
       * the login is ready for the next vault all the same, and its host hears that the
       * session ended. The failure is logged by its type: thrown from there, it would keep the
       * vault's view open.
       */
      public async Task Case35_ClipboardFailsAtAnAutoLogout_TheLoginIsStillReset()
      {
         string testName = nameof(Case35_ClipboardFailsAtAnAutoLogout_TheLoginIsStillReset);
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         UnitTestsHelper.CreateTestDatabase(passkeys, testName).Close();
         _ = _configureHost(UnitTestsHelper.ComputeDatabaseFileDirectory(testName));
         FakeClipboardService clipboard = (FakeClipboardService)AppServices.Clipboard!;
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         RecordingLog log = new();
         AppServices.Log = log;
         using LoginViewModel viewModel = new();
         int ends = 0;
         viewModel.SessionEnded += (_, _) => ends++;
         await viewModel.SubmitUsernameAsync(testName);
         _ = (await _submitAsync(viewModel, passkeys[0])).Should().BeTrue();
         ui.RunPending();
         Database database = (Database)viewModel.Database!;
         clipboard.Clearing = static () => throw new InvalidOperationException("clipboard");

         await Task.Run(() => database.Close(logCloseEvent: true, loginTimeoutReached: true));
         _ = viewModel.IsLoggedIn.Should().BeTrue("the UI thread was busy");
         Action goOn = ui.RunPending;

         _ = goOn.Should().NotThrow();
         _ = viewModel.IsLoggedIn.Should().BeFalse();
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = AppServices.Session.Database.Should().BeNull();
         _ = ends.Should().Be(1);
         _ = log.Messages.Where(static m => m.StartsWith("ERROR ", StringComparison.Ordinal))
            .Should().Equal("ERROR Ending the session of a closed vault failed: InvalidOperationException (0x80131509)");

         clipboard.Clearing = null;
         ui.RunPending();
         UnitTestsHelper.ClearTestEnvironment(testName);
      }

      /// <summary>A host that keeps its vaults in a folder of the user, which holds one.</summary>
      private static FolderHost _configureFolderHost(out string[] passkeys, [CallerMemberName] string testName = "")
      {
         UnitTestsHelper.ClearTestEnvironment(testName);
         passkeys = UnitTestsHelper.GetRandomStringArray(1);
         UnitTestsHelper.CreateTestDatabase(passkeys, testName).Close();
         _ = _configureHost(InMemoryVaultFolders.Folder);
         FolderHost host = new();
         host.Folders.Put(FolderHost.Vault, UnitTestsHelper.ReadVault(testName));
         AppServices.VaultSources = host.Vaults;
         UnitTestsHelper.ClearTestEnvironment(testName);
         return host;
      }

      /// <summary>A login that is done with its first questions to the folder.</summary>
      private static async Task<LoginViewModel> _newLoginAsync()
      {
         LoginViewModel viewModel = new();
         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();
         return viewModel;
      }

      private static Task _openFromFolderAsync(LoginViewModel viewModel, FolderHost host, [CallerMemberName] string testName = "")
      {
         viewModel.SelectVault(host.Vaults.Locate(InMemoryVaultFolders.Folder, FolderHost.Vault), FolderHost.Vault);
         return viewModel.SubmitUsernameAsync(testName);
      }

      private static Task<bool> _submitAsync(LoginViewModel viewModel, string passkey)
         => viewModel.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey });

      /// <summary>A closed vault with an unsaved service, so that the next login finds an autosave.</summary>
      private static string[] _createVaultWithAutoSave(string testName)
      {
         UnitTestsHelper.ClearTestEnvironment(testName);
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase previous = UnitTestsHelper.CreateTestDatabase(passkeys, testName);
         _ = previous.User!.AddService("PendingService");
         previous.Close();
         return passkeys;
      }

      private static FakeTimerFactory _configureIdleTimeout(int seconds)
      {
         FakeTimerFactory timers = new();
         AppServices.Timers = timers;
         AppServices.Settings = new JsonAppSettingsStore(AppServices.Paths!);
         AppServices.Settings.Current.LoginIdleTimeoutSeconds = seconds;
         return timers;
      }

      private static FakeDialogService _configureHost(string defaultDatabaseDirectory)
      {
         FakeDialogService dialogs = new();
         AppServices.Reset();
         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Dialogs = dialogs;
         AppServices.Paths = new FakeAppPaths(defaultDatabaseDirectory);
         AppServices.VaultSources = new PathVaultSourceFactory();
         AppServices.Clipboard = new FakeClipboardService();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
         return dialogs;
      }
   }
}
