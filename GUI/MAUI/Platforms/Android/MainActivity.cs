using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content.PM;
using Android.OS;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>The single Android activity, and the only exported component (launcher).</summary>
   [SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "Created by the Android runtime through its generated Java wrapper.")]
   [Activity(
      Theme = "@style/Maui.SplashTheme",
      MainLauncher = true,
      LaunchMode = LaunchMode.SingleTop,
      ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
   public class MainActivity : MauiAppCompatActivity
   {
      protected override void OnCreate(Bundle? savedInstanceState)
      {
         base.OnCreate(savedInstanceState);

         // Tapjacking: drop touches delivered while another app's window covers this one.
         // Set on the decor view, it filters touches for every view of the activity window.
         if (Window?.DecorView is { } decorView)
         {
            decorView.FilterTouchesWhenObscured = true;
         }
      }
   }
}
