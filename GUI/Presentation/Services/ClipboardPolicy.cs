using Upsilon.Apps.Passkey.GUI.Presentation.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>User-setting driven delays for secrets shown or copied from vault editors.</summary>
   internal static class ClipboardPolicy
   {
      /// <summary>Clipboard auto-clear delay in seconds from the user settings; 0 disables it.</summary>
      public static int AutoClearAfter
         => AppServices.Session.User?.Settings.CleaningClipboardTimeout ?? 0;

      /// <summary>QR display delay in milliseconds from the user settings; 0 keeps it until closed.</summary>
      public static int ShowSecretDelay
         => AppServices.Session.User?.Settings.ShowPasswordDelay ?? 0;

      /// <summary>Shows <paramref name="secret"/> as a QR code through the host dialogs.</summary>
      public static Task ShowQrCodeAsync(string? secret)
         => string.IsNullOrEmpty(secret)
            ? Task.CompletedTask
            : ShowQrCodeAsync(secret, ShowSecretDelay);

      /// <summary>
      /// Shows <paramref name="secret"/> as a QR code through the host dialogs, for
      /// <paramref name="delay"/> milliseconds (0 keeps it until closed). An empty
      /// secret shows nothing.
      /// </summary>
      public static async Task ShowQrCodeAsync(string? secret, int delay)
      {
         if (!string.IsNullOrEmpty(secret) && AppServices.Dialogs is { } dialogs)
         {
            _ = await dialogs.ShowAsync(new ShowQrCodeRequest(secret, delay)).ConfigureAwait(true);
         }
      }
   }
}
