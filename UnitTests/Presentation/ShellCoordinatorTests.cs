using FluentAssertions;
using System.Globalization;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// From the login to the vault and back: <see cref="ShellCoordinator"/> and
   /// the <see cref="VaultSurface"/> it hands to the host. Most cases close the
   /// vault while it is shown, as the WPF modal does.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class ShellCoordinatorTests
   {
      private const string TEST_USERNAME = nameof(ShellCoordinatorTests);
      private const string SESSION_ENDED = "session ended";

      private readonly FakeShellNavigator _navigator = new();
      private readonly RecordingThemePlatform _theme = new();
      private LoginViewModel _login = null!;
      private ShellCoordinator _shell = null!;
      private Func<bool> _isUpdateBusy = static () => false;

      [TestInitialize]
      public async Task InitializeAsync()
      {
         LocalizationService.DetectSystemLanguageCode = static () => LocalizationService.DefaultLanguageCode;
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
         ViewModelTestServices.InstallLogin(UnitTestsHelper.ComputeDatabaseFileDirectory(TEST_USERNAME));
         AppServices.Theme = _theme;

         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         IDatabase created = UnitTestsHelper.CreateTestDatabase(passkeys, TEST_USERNAME);
         created.User!.Settings.Language = "fr";
         created.User.Settings.Theme = ThemePreferences.DarkCode;
         created.User.Settings.Accent = AccentPreferences.VioletCode;
         created.Save();
         created.Close();

         _login = new LoginViewModel();
         _shell = new ShellCoordinator(_login, _navigator, () => _isUpdateBusy());
         await _login.SubmitUsernameAsync(TEST_USERNAME);
         foreach (string passkey in passkeys)
         {
            _ = await _login.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey });
         }

         _ = _login.IsLoggedIn.Should().BeTrue();
         AppServices.Session.SessionChanged += (_, _) => _navigator.Log.Add(SESSION_ENDED);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _shell.Dispose();
         _login.Dispose();
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TEST_USERNAME);
      }

      [TestMethod]
      /*
       * The vault shows in its own language, theme and accent. After a logout,
       * the login comes back reset, repainted in Windows' look, once the vault
       * view, the other session views and the session are gone, in that order.
      */
      public async Task Case01_Logout_TearsTheVaultDown_ThenShowsTheLogin()
      {
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         string? vaultLanguage = null;
         string? loginLanguage = null;
         int resets = 0;
         int cleared = 0;
         _login.CredentialsReset += (_, _) => resets++;
         _navigator.ShowingVault = vault =>
         {
            vaultLanguage = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            _ = _theme.Themes[^1].Should().Be(ThemePreferences.DarkCode);
            _ = _theme.Accents[^1].Should().Be(AccentPreferences.VioletCode);
            _ = _shell.Vault.Should().BeSameAs(vault);
            _ = vault.IsCloseRequested.Should().BeFalse();
            cleared = ViewModelTestServices.Clipboard.ClearCount;

            vault.ViewModel.LogoutCommand.Execute(null);
         };
         _navigator.ClosingSessionViews = () => _ = AppServices.Session.User.Should().NotBeNull("the session still runs");
         _navigator.ShowingLogin = () =>
         {
            loginLanguage = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            _ = _shell.Vault.Should().BeNull();
         };

         VaultEnd end = await _shell.ShowVaultAsync();

         _ = end.Should().Be(VaultEnd.Logout);
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.VaultClosed,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED,
            FakeShellNavigator.LoginShown);
         _ = vaultLanguage.Should().Be("fr");
         _ = loginLanguage.Should().Be(LocalizationService.DefaultLanguageCode);
         _ = _theme.Themes[^1].Should().Be(ThemePreferences.SystemCode);
         _ = _theme.Accents[^1].Should().Be(AccentPreferences.DefaultCode);
         _ = _theme.LastForceRefresh.Should().BeTrue("a hidden login view may have missed the change");
         _ = resets.Should().Be(1);
         _ = _login.DatabaseOpened.Should().BeFalse();
         _ = AppServices.Session.Database.Should().BeNull();
         _ = ViewModelTestServices.Clipboard.ClearCount.Should().BeGreaterThan(cleared);
      }

      [TestMethod]
      /*
       * A host whose ShowVault returns at once (MAUI): the coordinator waits for
       * the view to close. A logout during a save is ignored, a later one is not.
      */
      public async Task Case02_LogoutWhileSaving_IsIgnored()
      {
         Task<VaultEnd> shown = _shell.ShowVaultAsync();
         VaultSurface vault = _navigator.Vault!;
         bool logoutTried = false;
         vault.ViewModel.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(UserServicesViewModel.IsSaving) && vault.ViewModel.IsSaving)
            {
               logoutTried = true;
               vault.ViewModel.LogoutCommand.Execute(null);
            }
         };

         await vault.ViewModel.SaveAsync();

         _ = logoutTried.Should().BeTrue();
         _ = vault.IsCloseRequested.Should().BeFalse();
         _ = shown.IsCompleted.Should().BeFalse();

         vault.ViewModel.LogoutCommand.Execute(null);

         _ = (await shown).Should().Be(VaultEnd.Logout);
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * Core closes the database on its session timer thread: nothing happens
       * there, the vault closes once the UI thread gets to it.
      */
      public async Task Case03_AutoLogout_ClosesTheVaultFromTheUiThread()
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         _navigator.ShowingVault = vault =>
         {
            _login.Database!.Close();
            _ = vault.IsCloseRequested.Should().BeFalse();
            _ = _navigator.Log.Should().Equal(FakeShellNavigator.VaultShown);

            ui.RunPending();
            _ = vault.End.Should().Be(VaultEnd.SessionEnded);
         };

         VaultEnd end = await _shell.ShowVaultAsync();

         _ = end.Should().Be(VaultEnd.SessionEnded);
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.VaultClosed,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED,
            FakeShellNavigator.LoginShown);
         _ = _login.DatabaseOpened.Should().BeFalse();
      }

      [TestMethod]
      /*
       * Code of the app that ends the session itself (credential change,
       * background lock): the vault closes inside the call, and its view model
       * is gone before Windows' language is applied.
      */
      public async Task Case04_SessionEndedByTheApp_ClosesTheVaultInTheCall()
      {
         int refreshed = 0;
         _navigator.ShowingVault = vault =>
         {
            vault.ViewModel.LanguageRefreshed += (_, _) => refreshed++;
            void onLanguageChanged(object? sender, EventArgs e) => vault.ViewModel.OnLanguageChanged();

            LocalizationService.LanguageChanged += onLanguageChanged;
            try
            {
               AppServices.Session.EndSession();
            }
            finally
            {
               LocalizationService.LanguageChanged -= onLanguageChanged;
            }

            _ = _navigator.Log.Should().Equal(
               FakeShellNavigator.VaultShown,
               FakeShellNavigator.VaultClosed,
               FakeShellNavigator.SessionViewsClosed,
               SESSION_ENDED);
         };

         VaultEnd end = await _shell.ShowVaultAsync();

         _ = end.Should().Be(VaultEnd.SessionEnded);
         _ = refreshed.Should().Be(0);
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * Without a logged in session (never logged in, or ended since the login
       * returned), no vault shows: the login does, reset.
      */
      public async Task Case05_NoSessionLeft_ShowsTheLoginInstead()
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         _login.Database!.Close();
         _ = _login.IsLoggedIn.Should().BeTrue("the end of the session is still queued");

         _ = (await _shell.ShowVaultAsync()).Should().Be(VaultEnd.SessionEnded);
         ui.RunPending();
         _ = _login.DatabaseOpened.Should().BeFalse();

         _ = (await _shell.ShowVaultAsync()).Should().Be(VaultEnd.SessionEnded);

         _ = _navigator.Vault.Should().BeNull();
         _ = _navigator.Log.Where(x => x != SESSION_ENDED).Should().Equal(
            FakeShellNavigator.LoginShown,
            FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * The session ends while the vault's view model is built, before the
       * surface listens for it: the vault is torn down without being shown.
      */
      public async Task Case06_SessionEndsBeforeTheSurfaceListens_NeverShowsTheVault()
      {
         AppServices.Ui = new QueuedUiDispatcher();
         AppServices.Timers = new InterruptingTimerFactory(() => _login.Database!.Close());

         VaultEnd end = await _shell.ShowVaultAsync();

         _ = end.Should().Be(VaultEnd.SessionEnded);
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.SessionViewsClosed,
            FakeShellNavigator.LoginShown);
         _ = AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * The user closes the vault while no offline leak filter update runs: the
       * app exits without a question, and the login stays hidden, reset.
      */
      public async Task Case07_ClosedByTheUser_ExitsWithoutShowingTheLogin()
      {
         Task? closing = null;
         _navigator.ShowingVault = _ => closing = _navigator.CloseVaultByUserAsync();
         using ShellCoordinator withDefaults = new(_login, _navigator);

         VaultEnd end = await withDefaults.ShowVaultAsync();
         await closing!;

         _ = end.Should().Be(VaultEnd.Exit);
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(0);
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.VaultClosed,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED);
         _ = _login.DatabaseOpened.Should().BeFalse();
      }

      [TestMethod]
      [DataRow((int)DialogResult.Yes, (int)VaultEnd.ExitContinueUpdate)]
      [DataRow((int)DialogResult.No, (int)VaultEnd.ExitCancelUpdate)]
      /*
       * While an offline leak filter update runs, closing the vault asks first.
       * Cancel keeps it open, and it can be closed again.
      */
      public async Task Case08_ClosedDuringAnUpdate_AsksFirst(int answer, int expected)
      {
         _isUpdateBusy = static () => true;
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         Task<VaultEnd> shown = _shell.ShowVaultAsync();
         VaultSurface vault = _navigator.Vault!;

         dialogs.ConfirmAnswer = DialogResult.Cancel;
         await _navigator.CloseVaultByUserAsync();
         _ = dialogs.ConfirmCount.Should().Be(1);
         _ = vault.IsCloseRequested.Should().BeFalse();
         _ = vault.End.Should().Be(VaultEnd.Exit, "nothing is decided yet");
         _ = shown.IsCompleted.Should().BeFalse();

         dialogs.ConfirmAnswer = (DialogResult)answer;
         await _navigator.CloseVaultByUserAsync();

         _ = (await shown).Should().Be((VaultEnd)expected);
         _ = dialogs.ConfirmCount.Should().Be(2);
         _ = _navigator.Log.Should().NotContain(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * The update ends between the refused close and the prompt: the vault
       * closes without a question.
      */
      public async Task Case09_UpdateOverBeforeThePrompt_ExitsWithoutAsking()
      {
         int asked = 0;
         _isUpdateBusy = () => asked++ == 0;
         Task? closing = null;
         _navigator.ShowingVault = _ => closing = _navigator.CloseVaultByUserAsync();

         VaultEnd end = await _shell.ShowVaultAsync();
         await closing!;

         _ = end.Should().Be(VaultEnd.Exit);
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(0);
      }

      [TestMethod]
      /*
       * The session ends while the exit prompt is up: the vault view waits for
       * the prompt to go, then closes, and the end of the session wins over the
       * answer. Meanwhile a second close or a logout changes nothing.
      */
      public async Task Case10_SessionEndsDuringThePrompt_WinsOverTheAnswer()
      {
         _isUpdateBusy = static () => true;
         FakeDialogService dialogs = ViewModelTestServices.Dialogs;
         dialogs.ConfirmAnswer = DialogResult.Yes;
         dialogs.Confirming = () =>
         {
            VaultSurface vault = _navigator.Vault!;
            _ = vault.OnClosing().Should().BeFalse();
            _ = vault.RequestCloseAsync().IsCompletedSuccessfully.Should().BeTrue();
            vault.RequestLogout();
            _ = vault.IsCloseRequested.Should().BeFalse();

            _login.Database!.Close();
            _ = vault.IsCloseRequested.Should().BeTrue();
            _ = vault.OnClosing().Should().BeFalse("the prompt is still up");
            _ = _navigator.Log.Should().NotContain(FakeShellNavigator.VaultClosed);
         };
         Task? closing = null;
         _navigator.ShowingVault = _ => closing = _navigator.CloseVaultByUserAsync();

         VaultEnd end = await _shell.ShowVaultAsync();
         await closing!;

         _ = end.Should().Be(VaultEnd.SessionEnded);
         _ = dialogs.ConfirmCount.Should().Be(1);
         _ = _navigator.Log.Should().ContainSingle(x => x == FakeShellNavigator.VaultClosed);
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * The session ends right after the answer, and the UI thread has not
       * heard of it yet: it still wins over the answer.
      */
      public async Task Case11_SessionEndsRightAfterTheAnswer_WinsOverIt()
      {
         QueuedUiDispatcher ui = new();
         AppServices.Ui = ui;
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;

         // Asked by the close, by the prompt before it shows, then after the answer.
         int asked = 0;
         _isUpdateBusy = () =>
         {
            if (++asked == 3)
            {
               _login.Database!.Close();
            }

            return true;
         };
         Task? closing = null;
         _navigator.ShowingVault = _ =>
         {
            closing = _navigator.CloseVaultByUserAsync();
            ui.RunPending();
         };

         VaultEnd end = await _shell.ShowVaultAsync();
         await closing!;

         _ = asked.Should().Be(3);
         _ = end.Should().Be(VaultEnd.SessionEnded);
         _ = _navigator.Log.Should().ContainSingle(x => x == FakeShellNavigator.VaultClosed);
      }

      [TestMethod]
      /*
       * The prompt fails after the session ended behind it: the failure reaches
       * the host, and the vault view does not stay without a session.
      */
      public async Task Case12_PromptFailsAfterTheSessionEnded_StillClosesTheVault()
      {
         _isUpdateBusy = static () => true;
         ViewModelTestServices.Dialogs.Confirming = () =>
         {
            _login.Database!.Close();
            throw new InvalidOperationException("prompt");
         };
         Task? closing = null;
         _navigator.ShowingVault = _ => closing = _navigator.CloseVaultByUserAsync();

         VaultEnd end = await _shell.ShowVaultAsync();

         Func<Task> close = () => closing!;
         _ = await close.Should().ThrowAsync<InvalidOperationException>();
         _ = end.Should().Be(VaultEnd.SessionEnded);
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      [DataRow(false)]
      [DataRow(true)]
      /*
       * The vault view goes away without asking, while the exit prompt is up or
       * not (the app shuts down): the vault is torn down once and the app
       * exits. Nothing that comes later has an effect.
      */
      public async Task Case13_ViewGone_TearsDownOnce_AndIgnoresTheRest(bool duringPrompt)
      {
         _isUpdateBusy = () => duringPrompt;
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.No;
         ViewModelTestServices.Dialogs.Confirming = _navigator.DropVault;
         Task? closing = null;
         _navigator.ShowingVault = vault =>
         {
            if (duringPrompt)
            {
               closing = _navigator.CloseVaultByUserAsync();
            }

            _navigator.DropVault();
            vault.RequestLogout();
            _ = vault.OnClosing().Should().BeTrue();
            closing ??= vault.RequestCloseAsync();
         };

         VaultEnd end = await _shell.ShowVaultAsync();
         await closing!;

         _ = end.Should().Be(VaultEnd.Exit);
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED);
      }

      [TestMethod]
      /*
       * One vault at a time: a second call is refused and leaves the first alone.
      */
      public async Task Case14_SecondVault_IsRefused()
      {
         Task<VaultEnd> shown = _shell.ShowVaultAsync();

         Func<Task> again = _shell.ShowVaultAsync;
         _ = await again.Should().ThrowAsync<InvalidOperationException>();
         _ = _shell.Vault.Should().BeSameAs(_navigator.Vault);
         _ = shown.IsCompleted.Should().BeFalse();

         _navigator.Vault!.RequestLogout();
         _ = (await shown).Should().Be(VaultEnd.Logout);
      }

      [TestMethod]
      /*
       * The host fails to show the vault: the session ends and the login comes
       * back, so that no open vault stays behind without a window.
      */
      public async Task Case15_VaultCannotBeShown_EndsTheSessionAndShowsTheLogin()
      {
         _navigator.ShowingVault = static _ => throw new InvalidOperationException("view");

         Func<Task> show = _shell.ShowVaultAsync;
         _ = await show.Should().ThrowAsync<InvalidOperationException>();

         _ = _shell.Vault.Should().BeNull();
         _ = AppServices.Session.Database.Should().BeNull();
         _ = _login.DatabaseOpened.Should().BeFalse();
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED,
            FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * A session view that fails to close does not keep the session open, nor
       * the login hidden.
      */
      public async Task Case16_SessionViewFailsToClose_StillEndsTheSession()
      {
         Task<VaultEnd> shown = _shell.ShowVaultAsync();
         _navigator.ClosingSessionViews = static () => throw new InvalidOperationException("view");

         Action logout = _navigator.Vault!.RequestLogout;
         _ = logout.Should().Throw<InvalidOperationException>();

         _ = (await shown).Should().Be(VaultEnd.Logout);
         _ = AppServices.Session.Database.Should().BeNull();
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * The login view closes for good while the vault is open: the vault view
       * closes, the session ends and the login is not shown again.
      */
      public async Task Case17_DisposedWithAnOpenVault_TearsItDown()
      {
         Task<VaultEnd> shown = _shell.ShowVaultAsync();

         _shell.Dispose();
         _shell.Dispose();

         _ = (await shown).Should().Be(VaultEnd.Exit);
         _ = AppServices.Session.Database.Should().BeNull();
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.VaultClosed,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED);

         Func<Task> again = _shell.ShowVaultAsync;
         _ = await again.Should().ThrowAsync<ObjectDisposedException>();
      }

      [TestMethod]
      /*
       * Without a UI dispatcher, an auto-logout would close the vault on Core's
       * timer thread: the host must register one first.
      */
      public void Case18_WithoutUiDispatcher_IsRefused()
      {
         AppServices.Ui = null;

         Action create = () => _ = new ShellCoordinator(_login, _navigator);

         _ = create.Should().Throw<InvalidOperationException>();
      }

      [TestMethod]
      /*
       * The host goes away while the exit prompt is up: the vault view closes at
       * once, and the answer that comes later has no effect.
      */
      public async Task Case19_DisposedDuringThePrompt_ClosesTheVaultAtOnce()
      {
         _isUpdateBusy = static () => true;
         ViewModelTestServices.Dialogs.ConfirmAnswer = DialogResult.Yes;
         bool closedDuringPrompt = false;
         ViewModelTestServices.Dialogs.Confirming = () =>
         {
            _shell.Dispose();
            closedDuringPrompt = _navigator.Log.Contains(FakeShellNavigator.VaultClosed);
         };
         Task? closing = null;
         _navigator.ShowingVault = _ => closing = _navigator.CloseVaultByUserAsync();

         VaultEnd end = await _shell.ShowVaultAsync();
         await closing!;

         _ = closedDuringPrompt.Should().BeTrue();
         _ = end.Should().Be(VaultEnd.Exit);
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.VaultClosed,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED);
      }

      [TestMethod]
      /*
       * The vault view closed but failed before it said so: the session ends
       * anyway once the view is gone.
      */
      public async Task Case20_ViewGoneWithoutAWord_StillEndsTheSession()
      {
         _navigator.ReportsClosed = false;
         Task? closing = null;
         IDatabase? attached = null;
         _navigator.ShowingVault = _ =>
         {
            closing = _navigator.CloseVaultByUserAsync();
            attached = AppServices.Session.Database;
         };

         VaultEnd end = await _shell.ShowVaultAsync();
         await closing!;

         _ = attached.Should().NotBeNull("the view did not say that it closed");
         _ = end.Should().Be(VaultEnd.Exit);
         _ = AppServices.Session.Database.Should().BeNull();
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.VaultClosed,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED);
      }

      [TestMethod]
      /*
       * The vault view does not close when asked to: the session ends at once
       * anyway, and the login comes back only once the view is gone.
      */
      public async Task Case21_ViewThatStays_LosesItsSession()
      {
         _navigator.ClosesOnRequest = false;
         Task<VaultEnd> shown = _shell.ShowVaultAsync();

         _navigator.Vault!.RequestLogout();

         _ = AppServices.Session.Database.Should().BeNull();
         _ = shown.IsCompleted.Should().BeFalse();
         _ = _navigator.Log.Should().Equal(
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED);

         await _navigator.CloseVaultByUserAsync();

         _ = (await shown).Should().Be(VaultEnd.Logout);
         _ = _navigator.Log.Should().EndWith([FakeShellNavigator.VaultClosed, FakeShellNavigator.LoginShown]);
      }

      [TestMethod]
      /*
       * The view was allowed to close and stayed open after all: the end of the
       * session still closes it.
      */
      public async Task Case22_CloseGivenUp_TheEndOfTheSessionStillClosesTheView()
      {
         Task<VaultEnd> shown = _shell.ShowVaultAsync();
         VaultSurface vault = _navigator.Vault!;
         _ = vault.OnClosing().Should().BeTrue();
         _ = vault.IsCloseRequested.Should().BeFalse();

         _login.Database!.Close();

         _ = (await shown).Should().Be(VaultEnd.SessionEnded);
         _ = _navigator.Log.Should().ContainSingle(x => x == FakeShellNavigator.VaultClosed);
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * The vault cannot be shown and its teardown fails too: the login comes
       * back all the same, and no vault is left in the way of the next one.
      */
      public async Task Case23_ShowAndTeardownFail_StillShowTheLogin()
      {
         _navigator.ShowingVault = static _ => throw new InvalidOperationException("view");
         _navigator.ClosingSessionViews = static () => throw new InvalidOperationException("session views");

         Func<Task> show = _shell.ShowVaultAsync;
         _ = await show.Should().ThrowAsync<InvalidOperationException>().WithMessage("session views");

         _ = _shell.Vault.Should().BeNull();
         _ = AppServices.Session.Database.Should().BeNull();
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * The user closes the vault, and the way back fails: the caller gets the
       * failure instead of a reason to exit, so the login shows rather than
       * leaving the app without a view.
      */
      public async Task Case24_ReturnFailsAfterAnExit_ShowsTheLogin()
      {
         _login.CredentialsReset += static (_, _) => throw new InvalidOperationException("reset");
         Task? closing = null;
         _navigator.ShowingVault = _ => closing = _navigator.CloseVaultByUserAsync();

         Func<Task> show = _shell.ShowVaultAsync;
         _ = await show.Should().ThrowAsync<InvalidOperationException>().WithMessage("reset");
         await closing!;

         _ = AppServices.Session.Database.Should().BeNull();
         _ = _navigator.Log.Should().EndWith(FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      [DataRow("exit")]
      [DataRow("logout")]
      [DataRow("auto-logout")]
      /*
       * The last write of the vault fails: here another program changed its file. However
       * the vault ends, the app does not exit, and the login tells it once it is shown. The
       * next username starts afresh.
      */
      public async Task Case25_LastWriteFails_ReturnsToTheLogin_WhichTellsIt(string end)
      {
         Database database = (Database)_login.Database!;
         _ = _login.User!.AddService("Last");
         List<string> told = [];
         _login.ErrorReported += (_, e) => told.Add($"{_navigator.Log[^1]}: {e.Message}");
         Task<VaultEnd> shown = _shell.ShowVaultAsync();
         File.SetLastWriteTimeUtc(database.DatabaseFile, File.GetLastWriteTimeUtc(database.DatabaseFile).AddMinutes(-5));

         switch (end)
         {
            case "exit":
               await _navigator.CloseVaultByUserAsync();
               break;
            case "logout":
               _navigator.Vault!.ViewModel.LogoutCommand.Execute(null);
               break;
            default:
               // On its timer's thread, Core has nobody else to give the failure to.
               Func<Task> expire = () => Task.Run(() => database.Close(logCloseEvent: true, loginTimeoutReached: true));
               _ = await expire.Should().ThrowAsync<ExternalVaultReplacedException>();
               break;
         }

         _ = (await shown).Should().Be(VaultEnd.SessionEnded);
         string message = Strings.Format(nameof(Strings.Login_CloseFailed), Strings.Error_VaultReplaced);
         _ = told.Should().Equal($"{FakeShellNavigator.LoginShown}: {message}");
         _ = _login.StatusMessage.Should().Be(message);
         _ = AppServices.Session.Database.Should().BeNull();

         await _login.SubmitUsernameAsync("somebody else");
         _ = _login.StatusMessage.Should().NotContain(message);
         _ = _login.HasCloseFailure.Should().BeFalse();
      }

      [TestMethod]
      /*
       * The user closes the vault while it saves: ignored, as a logout is, or they would not
       * learn that the save failed. Nothing is asked, and the vault can be closed after.
      */
      public async Task Case26_ClosedWhileSaving_IsIgnored()
      {
         Task<VaultEnd> shown = _shell.ShowVaultAsync();
         VaultSurface vault = _navigator.Vault!;
         Task? closing = null;
         vault.ViewModel.PropertyChanged += (_, e) =>
         {
            if (e.PropertyName == nameof(UserServicesViewModel.IsSaving) && vault.ViewModel.IsSaving)
            {
               _ = vault.OnClosing().Should().BeFalse();
               closing = _navigator.CloseVaultByUserAsync();
            }
         };

         await vault.ViewModel.SaveAsync();
         await closing!;

         _ = vault.IsCloseRequested.Should().BeFalse();
         _ = shown.IsCompleted.Should().BeFalse();
         _ = ViewModelTestServices.Dialogs.ConfirmCount.Should().Be(0);

         await _navigator.CloseVaultByUserAsync();
         _ = (await shown).Should().Be(VaultEnd.Exit);
      }

      [TestMethod]
      /*
       * A host whose display returns at once: .NET gives the thread its former culture back as
       * soon as the vault is shown. The vault stays in its own language all the same, and the
       * login comes back in the system's.
      */
      public async Task Case27_DisplayThatReturnsAtOnce_KeepsTheVaultsLanguage()
      {
         CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(LocalizationService.DefaultLanguageCode);
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         string english = Strings.Login_EnterPasskeys;

         Task<VaultEnd> shown = _shell.ShowVaultAsync();

         _ = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Should().Be(LocalizationService.DefaultLanguageCode, "the thread went back to it");
         _ = LocalizationService.Culture.TwoLetterISOLanguageName.Should().Be("fr");
         _ = Strings.Login_EnterPasskeys.Should().NotBe(english);

         await _navigator.CloseVaultByUserAsync();
         _ = await shown;

         _ = Strings.Login_EnterPasskeys.Should().Be(english);
      }

      [TestMethod]
      /*
       * What was typed at the login leaves its fields once, before the vault takes its place. The
       * login itself is reset later, with its session.
      */
      public async Task Case28_Fields_AreClearedOnceBeforeTheVaultShows()
      {
         const string FIELDS_CLEARED = "fields cleared";
         int resets = 0;
         int resetsWhileShown = -1;
         _login.CredentialsCleared += (_, _) => _navigator.Log.Add(FIELDS_CLEARED);
         _login.CredentialsReset += (_, _) => resets++;
         _navigator.ShowingVault = vault =>
         {
            resetsWhileShown = resets;
            vault.ViewModel.LogoutCommand.Execute(null);
         };

         _ = await _shell.ShowVaultAsync();

         _ = resetsWhileShown.Should().Be(0);
         _ = _navigator.Log.Should().Equal(
            FIELDS_CLEARED,
            FakeShellNavigator.VaultShown,
            FakeShellNavigator.VaultClosed,
            FakeShellNavigator.SessionViewsClosed,
            SESSION_ENDED,
            FakeShellNavigator.LoginShown);
      }

      [TestMethod]
      /*
       * Core tells the login first that the vault closed. Something fails there: it is logged,
       * without its message, and the vault's view still learns it and closes.
      */
      public async Task Case29_LoginListenerThatFails_DoesNotKeepTheVaultOpen()
      {
         RecordingLog log = new();
         AppServices.Log = log;
         _login.SessionEnded += static (_, _) => throw new InvalidOperationException("secret");
         Task<VaultEnd> shown = _shell.ShowVaultAsync();

         _login.Database!.Close();

         _ = (await shown).Should().Be(VaultEnd.SessionEnded);
         _ = _navigator.Log.Should().Contain(FakeShellNavigator.VaultClosed).And.EndWith([FakeShellNavigator.LoginShown]);
         _ = log.Messages.Where(static line => line.StartsWith("ERROR", StringComparison.Ordinal)).Should().ContainSingle().Which
            .Should().StartWith("ERROR Ending the session of a closed vault failed: InvalidOperationException").And.NotContain("secret");
      }

      /// <summary>Interrupts the first timer creation, inside the view model's constructor.</summary>
      private sealed class InterruptingTimerFactory(Action interrupt) : IUiTimerFactory
      {
         private readonly FakeTimerFactory _inner = new();

         public IUiTimer Create()
         {
            if (_inner.Last is null)
            {
               interrupt();
            }

            return _inner.Create();
         }
      }
   }
}
