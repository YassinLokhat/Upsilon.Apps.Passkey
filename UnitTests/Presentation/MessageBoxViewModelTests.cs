using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace UnitTests.Presentation
{
   /// <summary>A message or a question, on the hosts that have no message box of their own.</summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class MessageBoxViewModelTests
   {
      // The slowest one that Windows takes for a double click, by default. Android's are shorter.
      private static readonly TimeSpan _doubleTap = TimeSpan.FromMilliseconds(500);

      private ManualTimeProvider _time = new();

      [TestInitialize]
      public void Initialize()
      {
         ViewModelTestServices.Install();
         AppServices.Time = _time = new ManualTimeProvider();
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
      }

      [TestCleanup]
      public void Cleanup()
      {
         ViewModelTestServices.Reset();
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
      }

      [TestMethod]
      /*
       * The buttons of each question, in order. The last one is what leaving without an answer means,
       * so that a view closed by the user, or lost, needs no code of its own.
       */
      [DataRow((int)DialogButtons.OK, "OK", (int)DialogResult.OK)]
      [DataRow((int)DialogButtons.OKCancel, "OK, Cancel", (int)DialogResult.Cancel)]
      [DataRow((int)DialogButtons.YesNo, "Yes, No", (int)DialogResult.No)]
      [DataRow((int)DialogButtons.YesNoCancel, "Yes, No, Cancel", (int)DialogResult.Cancel)]
      public void Case01_Buttons_AndWhatLeavingMeans(int buttons, string texts, int left)
      {
         MessageBoxViewModel question = new("text", "title", (DialogButtons)buttons, DialogIcon.Question);

         _ = string.Join(", ", question.Choices.Select(static choice => choice.Text)).Should().Be(texts);
         _ = question.Result.Should().Be((DialogResult)left);
         question.OnClosed();
         _ = question.Result.Should().Be((DialogResult)left, "the host reads it once the view is closed");
      }

      [TestMethod]
      /*
       * Each button gives its own answer. The first one is final: a second press, while the view
       * closes, neither changes it nor asks to close again.
       */
      [DataRow((int)DialogResult.Yes)]
      [DataRow((int)DialogResult.No)]
      [DataRow((int)DialogResult.Cancel)]
      public void Case02_FirstAnswer_IsFinal(int answerValue)
      {
         DialogResult answer = (DialogResult)answerValue;
         MessageBoxViewModel question = new("text", "title", DialogButtons.YesNoCancel, DialogIcon.Warning);
         List<DialogResult> closings = [];
         question.CloseRequested += (_, _) => closings.Add(question.Result);
         _time.Advance(_doubleTap);

         question.Choices.Single(choice => choice.Answer == answer).Command.Execute(null);
         foreach (MessageBoxChoice choice in question.Choices)
         {
            choice.Command.Execute(null);
         }

         _ = closings.Should().Equal(answer);
         _ = question.Result.Should().Be(answer);
      }

      [TestMethod]
      /*
       * The view is closed, by the user or by a lock: a press that was already under way answers
       * nothing.
       */
      public void Case03_AnswerOnceClosed_DoesNothing()
      {
         MessageBoxViewModel question = new("text", "title", DialogButtons.YesNo, DialogIcon.Question);
         int closings = 0;
         question.CloseRequested += (_, _) => closings++;
         _time.Advance(_doubleTap);

         question.OnClosed();
         question.Choices[0].Command.Execute(null);

         _ = closings.Should().Be(0);
         _ = question.Result.Should().Be(DialogResult.No);
      }

      [TestMethod]
      /*
       * The language can change under the question. The buttons follow, in place: the one under the
       * finger is not replaced.
       */
      public void Case04_LanguageChanged_ButtonsFollow()
      {
         MessageBoxViewModel question = new("text", "title", DialogButtons.YesNoCancel, DialogIcon.None);
         MessageBoxChoice[] choices = [.. question.Choices];
         List<string?> changed = [];
         choices[0].PropertyChanged += (_, e) => changed.Add(e.PropertyName);

         _ = LocalizationService.Apply("fr");
         question.OnLanguageChanged();

         _ = question.Choices.Should().Equal(choices);
         _ = choices.Select(static choice => choice.Text).Should().Equal("Oui", "Non", "Annuler");
         _ = changed.Should().Equal(nameof(MessageBoxChoice.Text));
      }

      [TestMethod]
      /*
       * Many messages are put together from parts, and end with an empty line.
       */
      public void Case05_Text_IsTrimmed()
      {
         MessageBoxViewModel message = new("  first line\nlast line\n\n", "title", DialogButtons.OK, DialogIcon.Error);

         _ = message.Text.Should().Be("first line\nlast line");
         _ = message.Title.Should().Be("title");
         _ = message.Icon.Should().Be(DialogIcon.Error);
      }

      [TestMethod]
      /*
       * Two questions in a row have their buttons at the same place, and so does the one that was
       * covered by the first: the second tap of a double tap answers neither. The next tap does.
       */
      [DataRow((int)DialogButtons.YesNo, (int)DialogResult.Yes)]
      [DataRow((int)DialogButtons.OK, (int)DialogResult.OK)]
      public void Case06_SecondTapOfADoubleTap_AnswersNothing(int buttons, int answer)
      {
         MessageBoxViewModel message = new("text", "title", (DialogButtons)buttons, DialogIcon.Warning);
         int closings = 0;
         message.CloseRequested += (_, _) => closings++;

         // As slow as its view was to create.
         _time.Advance(_doubleTap);
         message.OnShown();
         message.Choices[0].Command.Execute(null);
         _ = closings.Should().Be(0);

         // Covered by another one for a while, then uncovered.
         _time.Advance(_doubleTap);
         message.OnShown();
         _time.Advance(_doubleTap - TimeSpan.FromMilliseconds(1));
         message.Choices[0].Command.Execute(null);
         _ = closings.Should().Be(0);

         _time.Advance(TimeSpan.FromMilliseconds(1));
         message.Choices[0].Command.Execute(null);
         _ = closings.Should().Be(1);
         _ = message.Result.Should().Be((DialogResult)answer);
      }
   }
}
