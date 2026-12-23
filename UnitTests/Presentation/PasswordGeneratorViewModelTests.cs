using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class PasswordGeneratorViewModelTests
   {
      private const string TestUsername = nameof(PasswordGeneratorViewModelTests);

      private LocalPasswordFactory _factory = new();

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
         _factory = new LocalPasswordFactory();
      }

      [TestCleanup]
      public void Cleanup()
      {
         ViewModelTestServices.Reset();
         UnitTestsHelper.ClearTestEnvironment(TestUsername);
      }

      [TestMethod]
      public void Case01_Alphabet_IncludesSelectedCharacterClasses()
      {
         PasswordGeneratorViewModel vm = new();

         vm.CheckIfLeaked = false;
         vm.IncludeNumerics = true;
         vm.IncludeUpperCaseAlphabet = true;
         vm.IncludeLowerCaseAlphabet = true;
         vm.IncludeSpecialCharacters = true;

         string alphabet = vm.Alphabet;
         var factory = AppServices.PasswordFactory;

         _ = alphabet.Should().Contain(factory.Numeric);
         _ = alphabet.Should().Contain(factory.UpperAlphabetic);
         _ = alphabet.Should().Contain(factory.LowerAlphabetic);
         _ = alphabet.Should().Contain(factory.SpecialChars);
      }

      [TestMethod]
      public void Case02_Alphabet_ExcludesDisabledCharacterClasses()
      {
         PasswordGeneratorViewModel vm = new();

         vm.CheckIfLeaked = false;
         vm.IncludeNumerics = false;
         vm.IncludeUpperCaseAlphabet = false;
         vm.IncludeLowerCaseAlphabet = true;
         vm.IncludeSpecialCharacters = false;

         string expected = AppServices.PasswordFactory.LowerAlphabetic;

         _ = vm.Alphabet.Should().Be(expected);
      }

      [TestMethod]
      public async Task Case03_GeneratePassword_RespectsLengthWithoutLeakCheck()
      {
         PasswordGeneratorViewModel vm = new();

         vm.CheckIfLeaked = false;
         vm.PasswordLength = 24;

         string password = await WaitForPasswordAsync(vm, expectedLength: 24).ConfigureAwait(false);

         _ = password.Should().HaveLength(24);
         _ = password.All(c => vm.Alphabet.Contains(c)).Should().BeTrue();
      }

      [TestMethod]
      public async Task Case04_CopyCommand_WritesGeneratedPasswordToClipboard()
      {
         PasswordGeneratorViewModel vm = new();

         vm.CheckIfLeaked = false;
         vm.GeneratePassword();
         string password = await WaitForPasswordAsync(vm, expectedLength: vm.PasswordLength).ConfigureAwait(false);

         ViewModelTestServices.Clipboard.Texts.Clear();
         vm.CopyCommand.Execute(null);

         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(password);
         _ = ViewModelTestServices.Clipboard.Texts.Should().ContainSingle().Which.Should().Be(password);
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter), "no vault says when to clear it");
      }

      [TestMethod]
      /*
       * The password field is painted by a converter over the theme brushes: a
       * theme change while the generator is open raises its state again.
      */
      public void Case05_OnThemeChanged_RaisesPasswordState()
      {
         PasswordGeneratorViewModel vm = new();

         // Drops the generation the constructor started, so its result cannot
         // raise the state in the theme change's place.
         vm.Close();
         List<string?> changed = [];
         vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         vm.OnThemeChanged();

         _ = changed.Should().Contain(nameof(vm.PasswordState));
      }

      [TestMethod]
      /*
       * With no vault open (login screen), a generated password is copied at
       * once, cleared after a fixed delay. Copy copies it again, for the same
       * delay: the countdown starts over.
      */
      public void Case06_NoVault_GeneratedPasswordIsCopiedAtOnce_WithTheFixedDelay()
      {
         AppServices.PasswordFactory = _factory;
         PasswordGeneratorViewModel vm = new() { IsActive = true };

         vm.RegenerateCommand.Execute(null);
         vm.PasswordLength = 12;

         _ = vm.GeneratedPassword.Should().HaveLength(12);
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(vm.GeneratedPassword);
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter));

         ViewModelTestServices.Clipboard.Texts.Clear();
         vm.CopyCommand.Execute(null);

         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal(vm.GeneratedPassword);
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter));
      }

      [TestMethod]
      /*
       * While a vault is open, a password generated on request goes to the
       * clipboard at once, cleared after the vault's delay: on regenerate and
       * when an option changes. Not text typed into the box, not while another
       * window is active, and nothing once the generator is closed.
      */
      public void Case07_VaultOpen_GeneratedPasswordIsCopiedAtOnce_WithTheVaultDelay()
      {
         _ = _startSession(cleaningClipboardTimeout: 15);
         PasswordGeneratorViewModel vm = new() { IsActive = true };

         vm.RegenerateCommand.Execute(null);

         _ = vm.GeneratedPassword.Should().NotBeEmpty();
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(vm.GeneratedPassword);
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(15));

         vm.PasswordLength = 12;

         _ = vm.GeneratedPassword.Should().HaveLength(12);
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(vm.GeneratedPassword);

         ViewModelTestServices.Clipboard.Texts.Clear();
         vm.GeneratedPassword = "typed by hand";

         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("text typed into the box is copied with Copy only");

         vm.IsActive = false;
         vm.RegenerateCommand.Execute(null);

         _ = vm.GeneratedPassword.Should().NotBeEmpty();
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("the user may have copied something in another window");

         vm.IsActive = true;
         vm.Close();
         vm.PasswordLength = 16;

         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("a closed generator copies nothing");
      }

      [TestMethod]
      /*
       * A vault that never clears the clipboard gets no automatic copy either:
       * the password would stay there after the generator closes. Copy still
       * copies it, and it is not cleared.
      */
      public void Case08_VaultWithoutAutoClear_GeneratedPasswordIsCopiedWithCopyOnly()
      {
         _ = _startSession(cleaningClipboardTimeout: 0);
         PasswordGeneratorViewModel vm = new() { IsActive = true };

         vm.RegenerateCommand.Execute(null);

         _ = vm.GeneratedPassword.Should().NotBeEmpty();
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty();

         vm.CopyCommand.Execute(null);

         _ = ViewModelTestServices.Clipboard.Texts.Should().Equal(vm.GeneratedPassword);
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().BeNull();
      }

      [TestMethod]
      /*
       * A slow result (a leak check waiting on the network) is copied with the
       * delay read when its generation started, and not at all once the vault
       * open then has closed: after a logout nothing would clear it.
      */
      public void Case09_SlowResult_KeepsTheStartDelay_AndIsDroppedAfterLogout()
      {
         IUser user = _startSession(cleaningClipboardTimeout: 15);
         PasswordGeneratorViewModel vm = new() { IsActive = true };

         _factory.Hold();
         vm.RegenerateCommand.Execute(null);
         user.Settings.CleaningClipboardTimeout = 40;
         _factory.Release();

         _ = vm.GeneratedPassword.Should().NotBeEmpty();
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(vm.GeneratedPassword);
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(15));

         ViewModelTestServices.Clipboard.Texts.Clear();
         _factory.Hold();
         vm.RegenerateCommand.Execute(null);
         AppServices.Session.EndSession();
         _factory.Release();

         _ = vm.GeneratedPassword.Should().NotBeEmpty("the result is still shown");
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("the vault that would clear it is closed");
      }

      [TestMethod]
      /*
       * The password shown on opening is copied too: when it lands once the
       * generator is active, and when it lands before the window is first
       * activated (copied on activation). Not on a later reactivation.
      */
      public void Case10_PasswordShownOnOpening_IsCopied()
      {
         _ = _startSession(cleaningClipboardTimeout: 15);
         _factory.Hold();
         PasswordGeneratorViewModel vm = new();

         vm.IsActive = true;
         _factory.Release();

         _ = vm.GeneratedPassword.Should().NotBeEmpty();
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(vm.GeneratedPassword);
         _ = ViewModelTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(15));

         ViewModelTestServices.Clipboard.Texts.Clear();
         PasswordGeneratorViewModel early = new();

         _ = early.GeneratedPassword.Should().NotBeEmpty();
         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("the window is not active yet");

         early.IsActive = true;

         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(early.GeneratedPassword);

         ViewModelTestServices.Clipboard.Texts.Clear();
         early.IsActive = false;
         early.IsActive = true;

         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("only the first activation copies a pending result");
      }

      [TestMethod]
      /*
       * Ticking "check if leaked" checks the password shown instead of leaving
       * it unchecked, and keeps it: it may be one pasted to be checked.
      */
      public void Case11_TickingLeakCheck_ChecksTheShownPassword()
      {
         const string pasted = "pasted to be checked";
         AppServices.PasswordFactory = _factory;
         _factory.MarkLeaked(pasted);
         PasswordGeneratorViewModel vm = new() { CheckIfLeaked = false };
         vm.GeneratedPassword = pasted;

         _ = vm.PasswordState.Should().NotBe(FieldVisualState.Leaked);

         vm.CheckIfLeaked = true;

         _ = vm.GeneratedPassword.Should().Be(pasted);
         _ = vm.PasswordState.Should().BeOneOf(FieldVisualState.Leaked, FieldVisualState.WeakAndLeaked);

         vm.CheckIfLeaked = false;

         _ = vm.PasswordState.Should().BeOneOf(FieldVisualState.Default, FieldVisualState.Weak);
      }

      /// <summary>
      /// Opens a test vault with <paramref name="cleaningClipboardTimeout"/>
      /// seconds of clipboard auto-clear, and generates with
      /// <see cref="_factory"/>.
      /// </summary>
      private IUser _startSession(int cleaningClipboardTimeout)
      {
         AppServices.PasswordFactory = _factory;
         IDatabase database = UnitTestsHelper.CreateTestDatabase(UnitTestsHelper.GetRandomStringArray(2), TestUsername);
         IUser user = database.User!;
         user.Settings.CleaningClipboardTimeout = cleaningClipboardTimeout;
         AppServices.Session.StartSession(database);

         return user;
      }

      private static async Task<string> WaitForPasswordAsync(PasswordGeneratorViewModel vm, int expectedLength, int timeoutMs = 5000)
      {
         DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

         while (vm.GeneratedPassword.Length != expectedLength)
         {
            if (DateTime.UtcNow >= deadline)
            {
               throw new TimeoutException(
                  $"Password generation did not complete in time (got length {vm.GeneratedPassword.Length}, expected {expectedLength}).");
            }

            await Task.Delay(20).ConfigureAwait(false);
         }

         return vm.GeneratedPassword;
      }

      /// <summary>
      /// The real generator without the network: leak checks only find the
      /// passwords marked leaked. It answers at once, unless <see cref="Hold"/>
      /// keeps the next answers back until <see cref="Release"/>, like a slow
      /// leak check.
      /// </summary>
      private sealed class LocalPasswordFactory : IPasswordFactory
      {
         private readonly IPasswordFactory _generator = UnitTestsHelper.PasswordFactory;
         private readonly HashSet<string> _leaked = new(StringComparer.Ordinal);

         // One gate per held answer. Two awaits on one task would not both
         // resume inline: the runtime runs only the first await continuation of
         // a task synchronously and queues the others, so the result would land
         // after the test's assertions.
         private readonly List<TaskCompletionSource> _held = [];
         private bool _holding;

         public bool HasLocalFilter => false;
         public string UpperAlphabetic => _generator.UpperAlphabetic;
         public string LowerAlphabetic => _generator.LowerAlphabetic;
         public string Numeric => _generator.Numeric;
         public string SpecialChars => _generator.SpecialChars;

         public void MarkLeaked(string password) => _ = _leaked.Add(password);

         public void Hold() => _holding = true;

         /// <summary>Lets the held answers through, in order, on the calling thread.</summary>
         public void Release()
         {
            _holding = false;
            TaskCompletionSource[] held = [.. _held];
            _held.Clear();

            foreach (TaskCompletionSource answer in held)
            {
               answer.SetResult();
            }
         }

         public string GeneratePassword(int length, string alphabet, bool checkIfLeaked = true)
            => _generator.GeneratePassword(length, alphabet, checkIfLeaked: false);

         public async Task<string> GeneratePasswordAsync(int length, string alphabet, bool checkIfLeaked = true, CancellationToken cancellationToken = default)
         {
            if (_holding)
            {
               TaskCompletionSource answer = new();
               _held.Add(answer);
               await answer.Task.ConfigureAwait(false);
            }

            return GeneratePassword(length, alphabet, checkIfLeaked);
         }

         public bool PasswordLeaked(string password) => _leaked.Contains(password);

         public Task<bool> PasswordLeakedAsync(string password, CancellationToken cancellationToken = default)
            => Task.FromResult(PasswordLeaked(password));
      }
   }
}
