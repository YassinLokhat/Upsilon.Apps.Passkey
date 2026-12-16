using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Temporary start page of the empty host: shows the application title and version,
   /// which also proves the host is wired to the shared presentation layer.
   /// </summary>
   internal sealed partial class PlaceholderPage : ContentPage
   {
      public PlaceholderPage()
      {
         InitializeComponent();
         _title.Text = AppServices.Info.Title;
      }
   }
}
