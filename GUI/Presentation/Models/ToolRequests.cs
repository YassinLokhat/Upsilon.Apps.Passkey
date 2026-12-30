using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>Opens the password generator; the result is the inserted password, or <c>null</c>.</summary>
   internal sealed record GeneratePasswordRequest : IViewRequest<string>;

   /// <summary>Picks or types an identifier among <paramref name="Identifiers"/>.</summary>
   internal sealed record InsertIdentifierRequest(IReadOnlyList<IIdentifier> Identifiers, IIdentifier? Current)
      : IViewRequest<IIdentifier>;

   /// <summary>Shows <paramref name="Content"/> as a QR code for <paramref name="DelayMilliseconds"/> (0 = until closed).</summary>
   internal sealed record ShowQrCodeRequest(string Content, int DelayMilliseconds) : IViewRequest<bool>
   {
      public override string ToString() => nameof(ShowQrCodeRequest);
   }

   /// <summary>
   /// Shows <paramref name="ViewModel"/>, where credentials are typed again. The answer of the host
   /// is not read: <see cref="CredentialsPrompt"/> only trusts what was typed there.
   /// </summary>
   internal sealed record ConfirmCredentialsRequest(CredentialsConfirmationViewModel ViewModel) : IViewRequest<bool>
   {
      public override string ToString() => nameof(ConfirmCredentialsRequest);
   }

   /// <summary>Picks a vault in a folder, on hosts that keep them in one (<see cref="Services.AppServices.FolderVaults"/>).</summary>
   internal sealed record PickVaultRequest : IViewRequest<PickedVault>;

   /// <summary>The vault to open.</summary>
   /// <param name="Location">Address given by <see cref="Ports.IVaultSourceFactory.Locate"/>: never shown nor logged.</param>
   /// <param name="FileName">Its name in the folder: <see cref="Localization.NameText"/> shows it.</param>
   internal sealed record PickedVault(string Location, string FileName)
   {
      public override string ToString() => nameof(PickedVault);
   }
}
