using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   /// <summary>A message, or a question: its sign, its title, its text, and its buttons.</summary>
   internal sealed partial class MessageBoxContent : DialogContent
   {
      private readonly MessageBoxViewModel _viewModel;

      public MessageBoxContent(MessageBoxViewModel viewModel)
      {
         ArgumentNullException.ThrowIfNull(viewModel);

         InitializeComponent();
         BindingContext = _viewModel = viewModel;

         (_icon.Text, string color) = viewModel.Icon switch
         {
            DialogIcon.Information => ("i", "InfoBrush"),
            DialogIcon.Warning => ("!", "WarningBrush"),
            DialogIcon.Error => ("✕", "DangerBrush"),
            DialogIcon.Question => ("?", "AccentBrush"),
            _ => (string.Empty, "ForegroundBrush"),
         };
         _icon.SetDynamicResource(Label.TextColorProperty, color);
         _icon.IsVisible = viewModel.Icon != DialogIcon.None;
      }

      public override void OnShown() => _viewModel.OnShown();
   }
}
