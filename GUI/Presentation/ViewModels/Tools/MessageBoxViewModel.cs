using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools
{
   /// <summary>
   /// A message, or a question and its buttons. The first answer is final, and the view closes on it.
   /// Leaving without one, whatever closes the view, counts as the last button.
   /// </summary>
   internal sealed class MessageBoxViewModel : ObservableObject, IDialogViewModel<DialogResult>, ILanguageRefreshable
   {
      // The longest double tap: 300 ms on Android, 500 ms on Windows, unless the user changed it.
      private static readonly TimeSpan _doubleTap = TimeSpan.FromMilliseconds(500);

      private long _shown = AppServices.Time.GetTimestamp();
      private bool _isOver;

      /// <summary>Texts are shown as given; only the buttons follow the language.</summary>
      public MessageBoxViewModel(string text, string title, DialogButtons buttons, DialogIcon icon)
      {
         ArgumentNullException.ThrowIfNull(text);
         ArgumentNullException.ThrowIfNull(title);

         Text = text.Trim();
         Title = title;
         Icon = icon;
         Choices = [.. _getAnswers(buttons).Select(answer => new MessageBoxChoice(answer, _answer))];
         Result = Choices[^1].Answer;
      }

      public string Text { get; }

      public string Title { get; }

      public DialogIcon Icon { get; }

      /// <summary>The buttons, in the order to show them.</summary>
      public IReadOnlyList<MessageBoxChoice> Choices { get; }

      /// <summary>Raised once, by the first answer: the host closes the view.</summary>
      public event EventHandler? CloseRequested;

      /// <summary>The answer; until there is one, that of the last button.</summary>
      public DialogResult Result { get; private set; }

      /// <summary>
      /// The view comes on screen, opened or no longer covered by another one. Its buttons do nothing for
      /// half a second: the second tap of a double tap was meant for what was there before.
      /// </summary>
      public void OnShown() => _shown = AppServices.Time.GetTimestamp();

      public void OnLanguageChanged()
      {
         foreach (MessageBoxChoice choice in Choices)
         {
            choice.OnLanguageChanged();
         }
      }

      /// <summary>A button pressed from now on changes nothing.</summary>
      public void OnClosed() => _isOver = true;

      private void _answer(DialogResult answer)
      {
         if (_isOver || AppServices.Time.GetElapsedTime(_shown) < _doubleTap)
         {
            return;
         }

         _isOver = true;
         Result = answer;
         CloseRequested?.Invoke(this, EventArgs.Empty);
      }

      private static DialogResult[] _getAnswers(DialogButtons buttons) => buttons switch
      {
         DialogButtons.OK => [DialogResult.OK],
         DialogButtons.OKCancel => [DialogResult.OK, DialogResult.Cancel],
         DialogButtons.YesNoCancel => [DialogResult.Yes, DialogResult.No, DialogResult.Cancel],
         _ => [DialogResult.Yes, DialogResult.No],
      };
   }

   /// <summary>A button of a <see cref="MessageBoxViewModel"/>.</summary>
   internal sealed class MessageBoxChoice : ObservableObject, ILanguageRefreshable
   {
      /// <summary>The button that gives <paramref name="answer"/> to <paramref name="choose"/>.</summary>
      public MessageBoxChoice(DialogResult answer, Action<DialogResult> choose)
      {
         ArgumentNullException.ThrowIfNull(choose);

         Answer = answer;
         Command = new RelayCommand(() => choose(answer));
      }

      public DialogResult Answer { get; }

      public ICommand Command { get; }

      public string Text => Answer switch
      {
         DialogResult.Yes => Strings.Button_Yes,
         DialogResult.No => Strings.Button_No,
         DialogResult.Cancel => Strings.Button_Cancel,
         _ => Strings.Button_OK,
      };

      public void OnLanguageChanged() => OnPropertyChanged(nameof(Text));
   }
}
