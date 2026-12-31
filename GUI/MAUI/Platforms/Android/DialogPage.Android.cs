using Android.Content;
using Android.Views.InputMethods;
using AndroidX.Fragment.App;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   internal sealed partial class DialogPage
   {
      // Tapjacking: Android gives a modal page a window of its own, which the filter of the activity's
      // does not reach.
      protected override void OnHandlerChanged()
      {
         base.OnHandlerChanged();
         (Handler?.PlatformView as Android.Views.View)?.FilterTouchesWhenObscured = true;
      }

      // The window belongs to a fragment that holds the one of the page.
      partial void _dismissWindow()
      {
         Fragment? fragment = Handler?.PlatformView is Android.Views.View view ? FragmentManager.FindFragment(view) as Fragment : null;
         while (fragment is not (null or DialogFragment))
         {
            fragment = fragment.ParentFragment;
         }

         (fragment as DialogFragment)?.DismissAllowingStateLoss();
      }

      partial void _hideKeyboard()
      {
         if (Handler?.PlatformView is Android.Views.View view
            && view.Context?.GetSystemService(Context.InputMethodService) is InputMethodManager keyboard)
         {
            _ = keyboard.HideSoftInputFromWindow(view.WindowToken, HideSoftInputFlags.None);
         }
      }
   }
}
