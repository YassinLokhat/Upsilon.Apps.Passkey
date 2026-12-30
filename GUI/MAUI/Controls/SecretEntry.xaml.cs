using System.ComponentModel;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Controls;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Controls
{
   /// <summary>
   /// A secret being typed, hidden except while the eye is held. ViewModels read it as an
   /// <see cref="ISecretInput"/>, when they need it; its text is never bound.
   /// </summary>
   internal sealed partial class SecretEntry : ContentView, ISecretInput
   {
      private readonly SecretField _field;
      private Window? _window;

      public SecretEntry()
      {
         InitializeComponent();
         _field = new SecretField(this, mirrorsPlaintext: false);
         _field.PropertyChanged += (_, _) => _show(_field.IsRevealed);
         _prepare();
         PropertyChanged += _onPropertyChanged;
         Loaded += _onLoaded;
         Unloaded += _onUnloaded;
      }

      /// <summary>The text changed: typed, pasted, written or cleared.</summary>
      public event EventHandler? Edited;

      /// <summary>The keyboard's Enter.</summary>
      public event EventHandler? Completed;

      public string Read() => _entry.Text ?? string.Empty;

      public void Write(string secret) => _entry.Text = secret;

      public void Clear()
      {
         _field.Mask();
         _entry.Text = string.Empty;
      }

      /// <summary>Gives the keyboard to the field.</summary>
      public bool FocusEntry() => _entry.Focus();

      /// <summary>What a platform needs once, before the field is on screen.</summary>
      partial void _prepare();

      /// <summary>Shows the characters, or dots: each platform has its own safe way.</summary>
      private partial void _show(bool isRevealed);

      private void _entry_TextChanged(object? sender, TextChangedEventArgs e) => Edited?.Invoke(this, EventArgs.Empty);

      private void _entry_Completed(object? sender, EventArgs e) => Completed?.Invoke(this, EventArgs.Empty);

      private void _eye_Pressed(object? sender, EventArgs e) => _field.Reveal();

      private void _eye_Released(object? sender, EventArgs e) => _field.Mask();

      // The release may never come: the field is disabled or hidden, its window is left, or the view
      // goes, with the finger or the mouse button still down.
      private void _onPropertyChanged(object? sender, PropertyChangedEventArgs e)
      {
         if (e.PropertyName is nameof(IsEnabled) or nameof(IsVisible))
         {
            _field.Mask();
         }
      }

      private void _onLoaded(object? sender, EventArgs e)
      {
         _window?.Deactivated -= _onWindowLeft;
         _window = Window;
         _window?.Deactivated += _onWindowLeft;
      }

      private void _onUnloaded(object? sender, EventArgs e)
      {
         _window?.Deactivated -= _onWindowLeft;
         _window = null;
         _field.Mask();
      }

      private void _onWindowLeft(object? sender, EventArgs e) => _field.Mask();
   }
}
