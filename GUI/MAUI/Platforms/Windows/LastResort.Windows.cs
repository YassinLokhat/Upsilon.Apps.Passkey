using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   internal static partial class LastResort
   {
      // e.Message, which repeats the error's own, is not logged either.
      static partial void _installPlatform()
         => Microsoft.UI.Xaml.Application.Current.UnhandledException += static (_, e)
            => e.Handled = UnexpectedErrors.Log(e.Exception, "The UI thread") && HasPage;
   }
}
