using System.Diagnostics.CodeAnalysis;

namespace Upsilon.Apps.Passkey.GUI.MAUI.WinUI
{
   /// <summary>WinUI application object: builds the MAUI app when the process starts.</summary>
   [SuppressMessage("Design", "CA1515:Consider making public types internal", Justification = "Instantiated by the Main method that the WinUI XAML compiler generates.")]
   public partial class App : MauiWinUIApplication
   {
      public App()
      {
         InitializeComponent();
      }

      protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
   }
}
