using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class PasswordGeneratorViewModelTests
   {
      [TestInitialize]
      public void Initialize() => ViewModelTestServices.Install();

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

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
       * Each generated password goes to the clipboard at once, without pressing
       * Copy: on regenerate and when an option changes. Text typed into the box
       * is not copied, nor is anything once the generator is closed.
      */
      public void Case06_GeneratedPassword_IsCopiedAtOnce()
      {
         PasswordGeneratorViewModel vm = new();
         vm.CheckIfLeaked = false;

         vm.RegenerateCommand.Execute(null);

         _ = vm.GeneratedPassword.Should().NotBeEmpty();
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(vm.GeneratedPassword);

         vm.PasswordLength = 12;

         _ = vm.GeneratedPassword.Should().HaveLength(12);
         _ = ViewModelTestServices.Clipboard.LastText.Should().Be(vm.GeneratedPassword);

         ViewModelTestServices.Clipboard.Texts.Clear();
         vm.GeneratedPassword = "typed by hand";

         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("only generated passwords are copied at once");

         vm.Close();
         vm.PasswordLength = 16;

         _ = ViewModelTestServices.Clipboard.Texts.Should().BeEmpty("a closed generator copies nothing");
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
   }
}
