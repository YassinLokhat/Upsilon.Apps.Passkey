using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Controls;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Controls
{
   /// <summary>
   /// "Copied. Clears in N s", while a copy waits for its clear. Follows the clipboard while it is
   /// on screen only.
   /// </summary>
   internal sealed partial class ClipboardStrip : ContentView
   {
      private readonly ClipboardStatusViewModel _viewModel = new();

      public ClipboardStrip()
      {
         InitializeComponent();
         _root.BindingContext = _viewModel;
         Loaded += (_, _) => _viewModel.Start();
         Unloaded += (_, _) => _viewModel.Stop();
      }
   }
}
