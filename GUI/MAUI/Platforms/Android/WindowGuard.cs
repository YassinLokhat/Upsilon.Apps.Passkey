using Android.OS;
using Android.Views;
using AndroidX.Fragment.App;
using View = Android.Views.View;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Protects the windows of the app before they are shown: the activity's, and the one that Android
   /// gives to a modal page, which takes nothing from it. The list of a <c>Picker</c> and a native alert
   /// are windows too, and do not come here: no secret may be shown in one.
   /// </summary>
   internal static class WindowGuard
   {
      private static readonly ModalPages _modalPages = new();

      /// <summary>Protects the window of every modal page that comes in <paramref name="fragments"/>, or in one of them.</summary>
      public static void ProtectModalPages(FragmentManager fragments)
      {
         ArgumentNullException.ThrowIfNull(fragments);
         fragments.RegisterFragmentLifecycleCallbacks(_modalPages, recursive: true);
      }

      /// <summary>Protects <paramref name="window"/>, and tells each time it gets the focus.</summary>
      public static void Protect(Android.Views.Window window)
      {
         ArgumentNullException.ThrowIfNull(window);

         // In no capture, and blank in the list of recent apps.
         window.AddFlags(WindowManagerFlags.Secure);

         // Only a hint: the menu of a field still offers autofill and, from Android 14, the system can too.
         View root = window.DecorView;
         root.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;

         // Tapjacking: a touch that goes through another app's window is dropped. From Android 12, the
         // overlays of other apps are not shown at all.
         root.FilterTouchesWhenObscured = true;
         if (OperatingSystem.IsAndroidVersionAtLeast(31))
         {
            window.SetHideOverlayWindows(true);
         }

         root.ViewTreeObserver?.WindowFocusChange += static (_, e) =>
         {
            if (e.HasFocus)
            {
               HostPorts.Lifecycle.GainFocus();
            }
         };
      }

      private sealed class ModalPages : FragmentManager.FragmentLifecycleCallbacks
      {
         // The window is there by then, and not on screen yet.
         public override void OnFragmentViewCreated(FragmentManager fm, AndroidX.Fragment.App.Fragment f, View v, Bundle? savedInstanceState)
         {
            if (f is AndroidX.Fragment.App.DialogFragment { Dialog.Window: { } window })
            {
               Protect(window);
            }
         }
      }
   }
}
