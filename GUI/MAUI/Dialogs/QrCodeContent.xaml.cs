using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   /// <summary>A secret as a QR code, until its delay is over or the user leaves it.</summary>
   internal sealed partial class QrCodeContent : DialogContent
   {
      public QrCodeContent(QrCodeViewModel viewModel)
      {
         ArgumentNullException.ThrowIfNull(viewModel);

         InitializeComponent();
         BindingContext = viewModel;
      }

      private void _ok_Clicked(object? sender, EventArgs e) => Dismiss();
   }
}
