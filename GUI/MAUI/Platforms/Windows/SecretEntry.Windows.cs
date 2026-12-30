using Microsoft.Maui.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Controls
{
   internal sealed partial class SecretEntry
   {
      partial void _prepare()
      {
         _entry.HandlerChanged += (_, _) => _keepToItself(_entry.Handler?.PlatformView as MauiPasswordTextBox);
         _eye.HandlerChanged += (_, _) => _hearEveryEnd(_eye.Handler?.PlatformView as UIElement);
      }

      private partial void _show(bool isRevealed) => _entry.IsPassword = !isRevealed;

      // MAUI gives back to a shown text the settings that the field had when it was hidden, and it hides
      // it before it applies those of the XAML: Windows would correct and complete a secret while it is
      // shown. Shown for a moment here, before it is on screen, the field remembers the right ones.
      private static void _keepToItself(MauiPasswordTextBox? field)
      {
         if (field is null)
         {
            return;
         }

         bool isHidden = field.IsPassword;
         field.IsPassword = false;
         field.IsSpellCheckEnabled = false;
         field.IsTextPredictionEnabled = false;
         field.InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Password) } };
         field.IsPassword = isHidden;
      }

      // MAUI only waits for the release, which Windows does not promise: the press also ends when the
      // pointer leaves the button, or when a scroll takes it.
      private void _hearEveryEnd(UIElement? eye)
      {
         PointerEventHandler mask = (_, _) => _field.Mask();
         eye?.AddHandler(UIElement.PointerExitedEvent, mask, handledEventsToo: true);
         eye?.AddHandler(UIElement.PointerCanceledEvent, mask, handledEventsToo: true);
         eye?.AddHandler(UIElement.PointerCaptureLostEvent, mask, handledEventsToo: true);
      }
   }
}
