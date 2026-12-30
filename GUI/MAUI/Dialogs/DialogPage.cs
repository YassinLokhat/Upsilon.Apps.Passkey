namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   /// <summary>
   /// The modal page that holds the open dialogs of a window, one over the other. Only the last one is
   /// on screen: nothing reaches those it covers, neither a finger, nor a key, nor the screen reader.
   /// </summary>
   internal sealed partial class DialogPage : ContentPage
   {
      private readonly Grid _layers = [];
      private DialogContent? _last;

      public DialogPage()
      {
         // Darkens what is beneath, in both themes.
         BackgroundColor = Color.FromArgb("#99000000");
         SafeAreaEdges = SafeAreaEdges.All;
         Content = _layers;
         LastResort.Watch(this);
      }

      /// <summary>The system's back button. The page itself never goes: <see cref="DialogHost"/> decides.</summary>
      public event EventHandler? BackPressed;

      /// <summary>Puts <paramref name="content"/> over the others.</summary>
      public void Add(DialogContent content)
      {
         _layers.Children.Add(content);
         _showLast();
      }

      /// <summary>Takes <paramref name="content"/> away, on top or not.</summary>
      public void Remove(DialogContent content)
      {
         ArgumentNullException.ThrowIfNull(content);

         // Hidden first: no longer seen, even if it cannot be taken away.
         content.IsVisible = false;
         _ = _layers.Children.Remove(content);
         _showLast();
      }

      /// <summary>
      /// Closes the window of the page, where it has one of its own, when that window comes after MAUI
      /// has let the page go: nothing else would.
      /// </summary>
      public void Abandon() => _dismissWindow();

      protected override bool OnBackButtonPressed()
      {
         BackPressed?.Invoke(this, EventArgs.Empty);
         return true;
      }

      partial void _dismissWindow();

      partial void _hideKeyboard();

      private void _showLast()
      {
         DialogContent? last = _layers.Children.LastOrDefault() as DialogContent;
         if (ReferenceEquals(last, _last))
         {
            return;
         }

         _last = last;
         foreach (DialogContent layer in _layers.Children.Cast<DialogContent>())
         {
            layer.IsVisible = ReferenceEquals(layer, last);
         }

         last?.OnShown();

         // Opened for a field that is no longer there, it would cover the buttons of this dialog.
         _hideKeyboard();
      }
   }
}
