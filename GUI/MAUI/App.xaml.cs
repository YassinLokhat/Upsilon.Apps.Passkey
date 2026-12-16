namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// The MAUI application. Until the desktop and phone shells exist, it opens one window
   /// on <see cref="PlaceholderPage"/>.
   /// </summary>
   internal sealed partial class App : Application
   {
      public App()
      {
         InitializeComponent();
      }

      protected override Window CreateWindow(IActivationState? activationState) => new(new PlaceholderPage());
   }
}
