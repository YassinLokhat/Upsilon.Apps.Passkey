using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Runtime;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>Android application object: builds the MAUI app when the process starts.</summary>
   [SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "Created by the Android runtime through its generated Java wrapper.")]
   [Application]
   public class MainApplication : MauiApplication
   {
      public MainApplication(IntPtr handle, JniHandleOwnership ownership)
         : base(handle, ownership)
      {
      }

      protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
   }
}
