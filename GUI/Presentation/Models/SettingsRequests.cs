namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>
   /// Opens the user (vault) settings; completes when the view closes. The
   /// host's handler first asks for the right to
   /// (<see cref="ViewModels.Settings.UserSettingsAccess.RequestAsync"/>), and shows nothing when
   /// it is refused.
   /// </summary>
   internal sealed record UserSettingsRequest : IViewRequest<bool>;

   /// <summary>Opens the application settings; completes when the view closes.</summary>
   internal sealed record AppSettingsRequest : IViewRequest<bool>;
}
