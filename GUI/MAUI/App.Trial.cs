#if DEBUG
using Upsilon.Apps.Passkey.GUI.MAUI.Dialogs;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   // Two dialogs that the login opens, and that go when the app comes back too late. One field each,
   // until their own views exist. In English only: a Release build has none of them.
   internal sealed partial class App
   {
      static partial void _addTrialViews(ViewRegistry views)
      {
         views.Register<GeneratePasswordRequest, string, PasswordGeneratorViewModel>(
            static _ => Task.FromResult<PasswordGeneratorViewModel?>(new()),
            static viewModel =>
            {
               Entry password = new();
               password.SetBinding(Entry.TextProperty, static (PasswordGeneratorViewModel source) => source.GeneratedPassword);
               return new TrialContent(viewModel, password);
            });
         views.Register<UserSettingsRequest, bool, UserSettingsViewModel>(
            static async _ => await UserSettingsAccess.RequestAsync().ConfigureAwait(true) is { } access ? new(access) : null,
            static viewModel =>
            {
               Entry username = new() { Placeholder = "Username" };
               username.SetBinding(Entry.TextProperty, static (UserSettingsViewModel source) => source.Username);
               return new TrialContent(viewModel, username);
            });
      }

      private sealed class TrialContent : DialogContent
      {
         public TrialContent(object viewModel, Entry field)
         {
            Button close = new() { Text = "Close" };
            close.Clicked += (_, _) => Dismiss();
            Border card = new() { Content = new VerticalStackLayout { field, close } };
            card.SetDynamicResource(StyleProperty, "DialogCard");
            Content = card;
            BindingContext = viewModel;
         }
      }
   }
}
#endif
