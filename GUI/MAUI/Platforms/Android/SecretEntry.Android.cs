using Android.Text.Method;
using Android.Widget;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Controls
{
   internal sealed partial class SecretEntry
   {
      // Only what is drawn changes. Without IsPassword the field would become an ordinary text: the
      // keyboard could learn from it, and its height often changes then, which moves the page under the
      // finger and ends the press on the eye.
      private partial void _show(bool isRevealed)
      {
         if (_entry.Handler?.PlatformView is not EditText native)
         {
            return;
         }

         int cursor = native.SelectionEnd;
         native.TransformationMethod = isRevealed ? null : PasswordTransformationMethod.Instance;
         native.SetSelection(Math.Max(cursor, 0));
      }
   }
}
