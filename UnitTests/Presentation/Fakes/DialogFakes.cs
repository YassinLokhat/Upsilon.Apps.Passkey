using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>A view that does not block, and that the user can leave.</summary>
   internal sealed class FakeDialogHostView : IDialogHostView
   {
      public event EventHandler? Closed;

      public int ShowCount { get; private set; }

      public int CloseCount { get; private set; }

      public bool IsShown { get; private set; }

      /// <summary>Whether anyone still listens to it.</summary>
      public bool HasListener => Closed is not null;

      /// <summary>Runs inside <see cref="Show"/>, which it can make fail.</summary>
      public Action? Showing { get; set; }

      /// <summary>Runs inside <see cref="Close"/>, which it can make fail.</summary>
      public Action? Closing { get; set; }

      public void Show()
      {
         ShowCount++;
         Showing?.Invoke();
         IsShown = true;
      }

      public void Close()
      {
         CloseCount++;
         Closing?.Invoke();
         IsShown = false;
      }

      /// <summary>The user leaves the view, or its window is lost.</summary>
      public void Leave() => Closed?.Invoke(this, EventArgs.Empty);
   }

   /// <summary>A dialog that answers on demand, and counts what the host does with it.</summary>
   internal sealed class FakeDialogViewModel : IDialogViewModel<string>, ILanguageRefreshable
   {
      public event EventHandler? CloseRequested;

      /// <summary>Settable without an answer: what the dialog would give if it were left.</summary>
      public string? Result { get; set; }

      public int ClosedCount { get; private set; }

      public int LanguageChanges { get; private set; }

      /// <summary>Whether anyone still listens to it.</summary>
      public bool HasListener => CloseRequested is not null;

      /// <summary>Runs inside <see cref="OnClosed"/>, once counted.</summary>
      public Action? Releasing { get; set; }

      public void Answer(string result)
      {
         Result = result;
         CloseRequested?.Invoke(this, EventArgs.Empty);
      }

      public void OnClosed()
      {
         ClosedCount++;
         Releasing?.Invoke();
      }

      public void OnLanguageChanged() => LanguageChanges++;
   }
}
