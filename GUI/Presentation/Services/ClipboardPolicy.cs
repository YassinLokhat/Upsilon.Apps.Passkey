using Upsilon.Apps.Passkey.GUI.Presentation.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Copies and shows the secrets of the open vault, for the delays of its settings.
   /// Without a delay, a copy would never be cleared and a QR code would stay until
   /// closed: once the vault is closed, its secrets are not copied, nor shown unless the
   /// caller read the delay before. Text the user selects and generated passwords may
   /// come from no vault: they are copied with none open too, for
   /// <see cref="NoVaultAutoClearAfter"/> seconds.
   /// </summary>
   internal static class ClipboardPolicy
   {
      /// <summary>
      /// Auto-clear delay in seconds of a copy made with no vault open (at the login, in
      /// the app settings), where no vault setting applies.
      /// </summary>
      public const int NoVaultAutoClearAfter = 30;

      /// <summary>
      /// Auto-clear delay in seconds of what can be copied with or without a vault: the
      /// open vault's (0 keeps the copy), else <see cref="NoVaultAutoClearAfter"/>.
      /// </summary>
      public static int AutoClearAfter
         => AppServices.Session.User?.Settings.CleaningClipboardTimeout ?? NoVaultAutoClearAfter;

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
      /// Copies <paramref name="text"/>, selected by the user in a field or a list, and
      /// cleared after <see cref="AutoClearAfter"/>: it can be a secret, and the system's
      /// own copy command would leave it on the clipboard and in its history.
      /// </summary>
      /// <returns>
      /// Whether the clipboard holds the text. To cut it, the host removes it from its
      /// field only then.
      /// </returns>
      public static bool CopySelection(string? text)
         => !string.IsNullOrEmpty(text)
            && AppServices.Clipboard?.TrySetText(text, AutoClearAfter) is true;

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
