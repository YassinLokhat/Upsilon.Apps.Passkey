using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The app leaves the screen and comes back (<see cref="AppBackground"/>): what is hidden
   /// and stored on the way out, and when the vault is locked on the way back.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class AppBackgroundTests
   {
      private const string USERNAME = nameof(AppBackgroundTests);

      private static readonly TimeSpan _delay = TimeSpan.FromSeconds(AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS);
      private static readonly TimeSpan _almost = TimeSpan.FromMilliseconds(1);

      private readonly FakeLifecycle _lifecycle = new();
      private readonly ManualTimeProvider _time = new();
      private readonly RecordingLog _log = new();
      private string[] _passkeys = [];

      private static bool _isLocked => AppServices.Session.Database is null;

      [TestInitialize]
      public void Initialize()
      {
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         UnitTestsHelper.ClearTestEnvironment(USERNAME);
         ViewModelTestServices.InstallLogin(UnitTestsHelper.ComputeDatabaseFileDirectory(USERNAME));
         AppServices.Log = _log;
         AppServices.Time = _time;
         AppServices.Lifecycle = _lifecycle;
         AppServices.Background = new AppBackground(_lifecycle);
      }

      [TestCleanup]
      public void Cleanup()
      {
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(USERNAME);
      }

      [TestMethod]
      /*
       * The vault stays open for a short absence, and is locked on the way back from a
       * longer one. Each departure counts from its own start.
       */
      public void Case01_Return_LocksOnlyAfterTheDelay()
      {
         IDatabase database = _startSession();

         _leaveFor(_delay - _almost);
         _ = AppServices.Session.Database.Should().BeSameAs(database);

         _lifecycle.Background();
         _time.Advance(_delay);
         _ = _isLocked.Should().BeFalse("the system may suspend a hidden app halfway through");
         _lifecycle.Resume();
         _ = _isLocked.Should().BeTrue();
      }

      [TestMethod]
      /*
       * With a delay of zero, every return locks; a return without a departure, as when the
       * app starts, does not.
       */
      public void Case02_ZeroDelay_LocksOnEveryReturn()
      {
         AppServices.Settings = _settings(0);
         _ = _startSession();

         _lifecycle.Resume();
         _lifecycle.Focus();
         _ = _isLocked.Should().BeFalse();

         _leaveFor(TimeSpan.Zero);
         _ = _isLocked.Should().BeTrue();
      }

      [TestMethod]
      /*
       * Whoever holds the device can set its clock back, and its steady clock can stop while
       * it sleeps: the longer of the two counts.
       */
      [DataRow(30, -3600, DisplayName = "The clock is set back")]
      [DataRow(0, 30, DisplayName = "The steady clock stops")]
      public void Case03_OneClockIsWrong_StillLocks(int steadySeconds, int clockShiftSeconds)
      {
         _ = _startSession();

         _lifecycle.Background();
         _time.Advance(TimeSpan.FromSeconds(steadySeconds));
         _time.ShiftClock(TimeSpan.FromSeconds(clockShiftSeconds));
         _lifecycle.Resume();

         _ = _isLocked.Should().BeTrue();
      }

      [TestMethod]
      /*
       * A picker that the app opens leaves two minutes to choose a file, even with a
       * delay of zero. It does not shorten a longer delay.
       */
      [DataRow(0, 120)]
      [DataRow(30, 120)]
      [DataRow(200, 200)]
      public void Case04_OwnPicker_LeavesTwoMinutes(int delaySeconds, int limitSeconds)
      {
         AppServices.Settings = _settings(delaySeconds);
         TimeSpan limit = TimeSpan.FromSeconds(limitSeconds);
         _ = _startSession();

         AppServices.Background!.ExpectPicker();
         _leaveFor(limit - _almost);
         _ = _isLocked.Should().BeFalse();

         AppServices.Background.ExpectPicker();
         _leaveFor(limit);
         _ = _isLocked.Should().BeTrue();
      }

      [TestMethod]
      /*
       * The two minutes are for one picker: neither the next departure nor one that comes
       * long after a picker that never opened gets them.
       */
      public void Case05_OwnPicker_CountsForItsOwnDepartureOnly()
      {
         _ = _startSession();
         AppServices.Background!.ExpectPicker();
         _leaveFor(_delay);
         _ = _isLocked.Should().BeFalse();
         _leaveFor(_delay);
         _ = _isLocked.Should().BeTrue();

         _ = _startSession();
         AppServices.Background.ExpectPicker();
         _time.Advance(TimeSpan.FromSeconds(10));
         _leaveFor(_delay);
         _ = _isLocked.Should().BeTrue("the picker did not open");
      }

      [TestMethod]
      /*
       * A config file changed by hand cannot leave the vault open for longer than the
       * maximum, nor make it lock less than a delay of zero.
       */
      [DataRow(int.MaxValue, AppSettings.MAX_BACKGROUND_LOCK_SECONDS)]
      [DataRow(-5, 0)]
      public void Case06_DelayOutOfRange_IsBroughtBack(int configured, int expectedSeconds)
      {
         AppServices.Settings = _settings(configured);
         _ = _startSession();

         _leaveFor(TimeSpan.FromSeconds(expectedSeconds));

         _ = _isLocked.Should().BeTrue();
      }

      [TestMethod]
      /*
       * The system may kill a hidden app without a word. A password still in its editor and
       * the edits not saved yet are in the vault's file once the departure returns: here,
       * the next login finds them.
       */
      public void Case07_Leaving_StoresWhatIsTyped()
      {
         IDatabase database = _startSession();
         IAccount account = database.User!.AddService("Service").AddAccount("Main", UnitTestsHelper.Ids("main@example.com"), "initial");
         using UserServicesViewModel viewModel = new("Test");
         _ = viewModel.TrySelectItem(account.ItemId).Should().BeTrue();
         viewModel.SelectedService!.SelectedAccount!.AttachPasswordInput(new FakeSecretInput { Value = "typed" });

         _lifecycle.Background();

         string file = database.DatabaseFile;
         byte[] left = UnitTestsHelper.ReadVault(USERNAME);
         viewModel.Dispose();
         AppServices.Session.EndSession();
         File.WriteAllBytes(file, left);
         using IDatabase reopened = UnitTestsHelper.OpenTestDatabase(_passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile, USERNAME);
         _ = reopened.User!.Services.Single().Accounts.Single().Password.Should().Be("typed");
      }

      [TestMethod]
      /*
       * Nothing leaves a callback of the system, which would end the process: a step that
       * fails is logged, and the others run.
       */
      public void Case08_FailingListener_StopsNothing()
      {
         _ = _startSession();
         int left = 0;
         AppServices.Background!.Leaving += static (_, _) => throw new InvalidOperationException("broken view");
         AppServices.Background.Leaving += (_, _) => left++;

         _leaveFor(_delay);

         _ = left.Should().Be(1);
         _ = _isLocked.Should().BeTrue();
         _ = _log.Messages.Should().ContainSingle(static message => message.Contains("Hiding the app failed", StringComparison.Ordinal));
      }

      [TestMethod]
      /*
       * A signal that the system sends twice does not start the time away again.
       */
      public void Case09_RepeatedDeparture_KeepsTheFirstOne()
      {
         _ = _startSession();

         _lifecycle.Background();
         _time.Advance(_delay - _almost);
         _lifecycle.Background();
         _time.Advance(_almost);
         _lifecycle.Resume();

         _ = _isLocked.Should().BeTrue();
      }

      [TestMethod]
      /*
       * When the system does not announce the return, the focus tells it. It also has the
       * clipboard look whether a copy is due, since a timer may have slept meanwhile.
       */
      public void Case10_FocusWithoutAReturn_LocksToo()
      {
         _ = _startSession();

         _lifecycle.Background();
         _time.Advance(_delay);
         _ = ViewModelTestServices.Clipboard.ClearIfDueCount.Should().Be(0);
         _lifecycle.Focus();

         _ = _isLocked.Should().BeTrue();
         _ = ViewModelTestServices.Clipboard.ClearIfDueCount.Should().Be(1);
      }

      [TestMethod]
      /*
       * A QR code on screen closes when the app leaves, once. A closed one is not told any more.
       */
      public void Case11_Leaving_ClosesTheQrCode()
      {
         int closings = 0;
         QrCodeViewModel shown = new("secret", 0);
         shown.CloseRequested += (_, _) => closings++;

         _lifecycle.Background();
         _lifecycle.Background();

         _ = closings.Should().Be(1);
         _ = shown.IsClosed.Should().BeTrue();

         QrCodeViewModel closed = new("secret", 0);
         closed.CloseRequested += (_, _) => closings++;
         closed.Close();
         _lifecycle.Background();
         _ = closings.Should().Be(1);
      }

      [TestMethod]
      /*
       * A login that is not finished starts again: nobody finds a vault half open. One that
       * is finished stays.
       */
      public async Task Case12_Leaving_ResetsAnUnfinishedLogin()
      {
         _startSession().Close();
         AppServices.Session.EndSession();
         using LoginViewModel viewModel = new();
         int resets = 0;
         viewModel.CredentialsReset += (_, _) => resets++;

         await viewModel.SubmitUsernameAsync(USERNAME);
         _ = viewModel.DatabaseOpened.Should().BeTrue();
         resets = 0;
         _lifecycle.Background();
         _ = viewModel.DatabaseOpened.Should().BeFalse();
         _ = resets.Should().Be(1);

         await viewModel.SubmitUsernameAsync(USERNAME);
         foreach (string passkey in _passkeys)
         {
            _ = await viewModel.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey });
         }

         _leaveFor(_delay - _almost);
         _ = viewModel.IsLoggedIn.Should().BeTrue();

         _leaveFor(_delay);
         _ = viewModel.IsLoggedIn.Should().BeFalse();
         _ = viewModel.StatusMessage.Should().BeEmpty("the vault closed well");
      }

      [TestMethod]
      /*
       * The vault is locked even when the clipboard cannot be cleared. Once the app has the
       * focus and that still fails, the login says, once, that a copied password may be in it:
       * after the reset that follows the end of a session too, until the next username.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case13_ClipboardThatCannotBeCleared_IsToldUntilTheNextUsername(bool isFailing)
      {
         using LoginViewModel viewModel = new();
         List<string> errors = [];
         viewModel.ErrorReported += (_, e) => errors.Add(e.Message);
         _ = _startSession();
         FakeClipboardPlatform platform = _copyPassword();
         platform.IsHeld = true;
         platform.Clearing = isFailing ? static () => throw new IOException("held") : null;

         _leaveFor(_delay);
         _ = _isLocked.Should().BeTrue();
         _ = viewModel.StatusMessage.Should().BeEmpty("the app does not have the focus yet");
         _ = errors.Should().BeEmpty();

         string told = Strings.Login_ClipboardNotCleared;
         _lifecycle.Focus();
         _ = viewModel.StatusMessage.Should().Be(told);
         _ = errors.Should().Equal(told);
         _lifecycle.Focus();
         viewModel.Reset();
         _ = viewModel.StatusMessage.Should().Be(told);
         _ = errors.Should().ContainSingle();

         await viewModel.SubmitUsernameAsync("nobody");
         viewModel.Reset();
         _ = viewModel.StatusMessage.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Once disposed, it follows the system no more.
       */
      public void Case14_Disposed_DoesNothing()
      {
         _ = _startSession();
         AppServices.Background!.Dispose();

         _leaveFor(TimeSpan.FromHours(1));

         _ = _isLocked.Should().BeFalse();
      }

      [TestMethod]
      /*
       * Leaving also sends the vault to the folder of the user, without waiting for the end
       * of the session: the app may never come back.
       */
      public async Task Case15_Leaving_SendsTheVaultToItsFolder()
      {
         _startSession().Close();
         AppServices.Session.EndSession();
         using FolderHost host = new();
         host.Folders.Put(FolderHost.Vault, UnitTestsHelper.ReadVault(USERNAME));
         AppServices.VaultSources = host.Vaults;
         using LoginViewModel viewModel = new();
         viewModel.SelectVault(host.Vaults.Locate(InMemoryVaultFolders.Folder, FolderHost.Vault), FolderHost.Vault);
         await viewModel.SubmitUsernameAsync(USERNAME);
         foreach (string passkey in _passkeys)
         {
            _ = await viewModel.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey });
         }

         byte[] before = host.Folders.Peek(FolderHost.Vault)!;
         _ = viewModel.User!.AddService("Pending");

         _lifecycle.Background();

         _ = (await AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30))).Should().BeTrue();
         _ = _isLocked.Should().BeFalse();
         _ = host.Folders.Peek(FolderHost.Vault).Should().NotEqual(before);
         viewModel.Reset();
      }

      [TestMethod]
      /*
       * The vault is locked on the way back, but its last changes cannot be written: here,
       * another program replaced its file meanwhile. The login says that they may be lost. A
       * clipboard that cannot be cleared either is told next to it, in the same dialog, once
       * the view of the vault is gone.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case16_LockWhoseLastWriteFails_IsToldByTheLogin(bool isClipboardHeld)
      {
         _startSession().Close();
         AppServices.Session.EndSession();
         using LoginViewModel viewModel = new();
         await viewModel.SubmitUsernameAsync(USERNAME);
         foreach (string passkey in _passkeys)
         {
            _ = await viewModel.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey });
         }

         _ = viewModel.User!.AddService("Pending");
         _copyPassword().IsHeld = isClipboardHeld;
         List<string> errors = [];
         viewModel.ErrorReported += (_, e) => errors.Add(e.Message);
         string file = viewModel.Database!.DatabaseFile;
         _lifecycle.Background();
         File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-5));
         _time.Advance(_delay);
         _lifecycle.Resume();
         _lifecycle.Focus();

         _ = _isLocked.Should().BeTrue();
         _ = viewModel.IsLoggedIn.Should().BeFalse();
         _ = viewModel.HasCloseFailure.Should().BeTrue();
         string lost = Strings.Format(nameof(Strings.Login_CloseFailed), Strings.Error_VaultReplaced);
         string told = isClipboardHeld ? $"{Strings.Login_ClipboardNotCleared} {lost}" : lost;
         _ = viewModel.StatusMessage.Should().Be(told);
         _ = errors.Should().BeEmpty("the view of the vault is still there");

         viewModel.TellCloseProblems();
         _ = errors.Should().Equal(told);
         _ = viewModel.HasCloseFailure.Should().BeFalse();
         viewModel.Reset();
         _ = viewModel.StatusMessage.Should().Be(told);
         viewModel.TellCloseProblems();
         _ = errors.Should().ContainSingle();
      }

      [TestMethod]
      /*
       * Android does not let the app see the clipboard before it has the focus: the copy goes a
       * moment after the vault is locked, and the login has nothing to say about it.
       */
      public void Case17_ClipboardClearedOnceTheAppHasTheFocus_IsNotTold()
      {
         using LoginViewModel viewModel = new();
         int errors = 0;
         viewModel.ErrorReported += (_, _) => errors++;
         _ = _startSession();
         FakeClipboardPlatform platform = _copyPassword();
         platform.IsHeld = true;

         _leaveFor(_delay);
         _ = _isLocked.Should().BeTrue();
         _ = platform.Content.Should().NotBeNull();
         platform.IsHeld = false;
         _lifecycle.Focus();

         _ = platform.Content.Should().BeNull();
         _ = viewModel.StatusMessage.Should().BeEmpty();
         _ = errors.Should().Be(0);
      }

      [TestMethod]
      /*
       * What was opened at the login goes after the same delay as a vault, and stays behind a picker
       * of the app for as long. No vault is needed for that.
       */
      public void Case18_LateReturn_IsTold_WithoutAVault()
      {
         int told = 0;
         AppServices.Background!.ReturnedLate += (_, _) => told++;

         _leaveFor(_delay - _almost);
         AppServices.Background.ExpectPicker();
         _leaveFor(TimeSpan.FromMinutes(2) - _almost);
         _ = told.Should().Be(0);

         _leaveFor(_delay);
         _ = told.Should().Be(1);
         _lifecycle.Focus();
         _ = told.Should().Be(1, "one departure, one return");
         _ = _log.Messages.Should().BeEmpty("nothing was locked");
      }

      [TestMethod]
      /*
       * Told before the vault is locked: what the login then says about that vault stays on screen.
       * A listener that fails is logged, and stops neither the others nor the lock.
       */
      public void Case19_LateReturn_IsToldBeforeTheLock_WhateverFails()
      {
         _ = _startSession();
         List<bool> lockedWhenTold = [];
         AppServices.Background!.ReturnedLate += static (_, _) => throw new InvalidOperationException("broken view");
         AppServices.Background.ReturnedLate += (_, _) => lockedWhenTold.Add(_isLocked);

         _leaveFor(_delay);

         _ = lockedWhenTold.Should().Equal(false);
         _ = _isLocked.Should().BeTrue();
         _ = _log.Messages.Should().ContainSingle(static message => message.Contains("Closing what was left open failed", StringComparison.Ordinal))
            .Which.Should().NotContain("broken view");
      }

      private static InMemorySettingsStore _settings(int backgroundLockSeconds)
         => new(new AppSettings { BackgroundLockSeconds = backgroundLockSeconds });

      /// <summary>A password copied for longer than any absence here, with the app's own clipboard.</summary>
      private FakeClipboardPlatform _copyPassword()
      {
         FakeClipboardPlatform platform = new();
         ClipboardService clipboard = new(platform, _time);
         AppServices.Clipboard = clipboard;
         clipboard.SetText("password", TimeSpan.FromHours(1));
         return platform;
      }

      private void _leaveFor(TimeSpan absence)
      {
         _lifecycle.Background();
         _time.Advance(absence);
         _lifecycle.Resume();
      }

      private IDatabase _startSession()
      {
         UnitTestsHelper.ClearTestEnvironment(USERNAME);
         _passkeys = UnitTestsHelper.GetRandomStringArray(2);
         IDatabase database = UnitTestsHelper.CreateTestDatabase(_passkeys, USERNAME);
         AppServices.Session.StartSession(database);
         return database;
      }
   }
}
