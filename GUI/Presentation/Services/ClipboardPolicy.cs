using Upsilon.Apps.Passkey.GUI.Presentation.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Copies and shows the secrets of the open vault, for the delays of its settings.
   /// Without a delay, a copy would never be cleared and a QR code would stay until
   /// closed: once the vault is closed, nothing is copied, and nothing is shown unless
   /// the caller read the delay before.
   /// </summary>
   internal static class ClipboardPolicy
   {
      /// <summary>
      /// Copies <paramref name="secret"/>, cleared after the vault's clipboard delay (0
      /// keeps it). An empty secret is not copied.
      /// </summary>
      public static void Copy(string? secret)
      {
         if (!string.IsNullOrEmpty(secret) && AppServices.Session.User is { } user)
         {
            AppServices.Clipboard?.SetText(secret, user.Settings.CleaningClipboardTimeout);
         }
      }

      /// <summary>
      /// Shows <paramref name="secret"/> as a QR code through the host dialogs, for the
      /// vault's display delay. An empty secret shows nothing.
      /// </summary>
      public static Task ShowQrCodeAsync(string? secret)
         => !string.IsNullOrEmpty(secret) && AppServices.Session.User is { } user
            ? ShowQrCodeAsync(secret, user.Settings.ShowPasswordDelay)
            : Task.CompletedTask;

      /// <summary>
      /// Shows <paramref name="secret"/> as a QR code through the host dialogs, for
      /// <paramref name="delay"/> milliseconds (0 keeps it until closed), which the
      /// caller read while the vault was open. An empty secret shows nothing.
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
