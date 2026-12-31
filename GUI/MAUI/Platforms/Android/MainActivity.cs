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
         WindowGuard.ProtectModalPages(SupportFragmentManager);
         base.OnCreate(savedInstanceState);
         WindowGuard.Protect(Window!);
      }

      // The base first here, and last in OnStop: once stopped, Android lets no dialog be taken away.
      protected override void OnStart()
      {
         base.OnStart();
         HostPorts.Lifecycle.Start();
      }

      protected override void OnStop()
      {
         HostPorts.Lifecycle.Stop(IsChangingConfigurations);
         base.OnStop();
      }

      // Android would keep what is typed, out of the app, to give it to the screen that it recreates.
      // MAUI builds that screen again without it.
      protected override void OnSaveInstanceState(Bundle outState)
      {
         ArgumentNullException.ThrowIfNull(outState);

         base.OnSaveInstanceState(outState);
         outState.Clear();
      }
   }
}
