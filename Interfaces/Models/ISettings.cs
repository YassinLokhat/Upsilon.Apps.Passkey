namespace Upsilon.Apps.Passkey.Interfaces.Models
{
   public interface ISettings
   {
      /// <summary>Minutes of inactivity before auto-logout.</summary>
      int LogoutTimeout { get; set; }

      /// <summary>Seconds to keep a copied secret on the clipboard.</summary>
      int CleaningClipboardTimeout { get; set; }

      /// <summary>
      /// Milliseconds to keep a QR-code window open (<c>0</c> = until dismissed).
      /// Named historically for password reveal; the WPF client uses it for QR display.
      /// </summary>
      int ShowPasswordDelay { get; set; }

      /// <summary>Max dated entries kept in password history.</summary>
      int NumberOfOldPasswordToKeep { get; set; }

      /// <summary>Months of activity history to retain.</summary>
      int NumberOfMonthActivitiesToKeep { get; set; }

      /// <summary>
      /// Which alert kind ids (<see cref="AlertKinds"/>) to surface to the user.
      /// </summary>
      AlertKindList AlertsToNotify { get; set; }

      /// <summary>
      /// Activity-log FieldValue when <see cref="Language"/>, <see cref="Theme"/> or
      /// <see cref="Accent"/> is cleared (back to the client's default). The stored
      /// setting remains empty; clients localize this sentinel at display time.
      /// Legacy logs may still contain <c>(app)</c>.
      /// </summary>
      const string FollowAppCode = "app";

      /// <summary>
      /// UI language of this vault: a code the client defines and reads (a
      /// culture name such as <c>en</c> or <c>fr</c>, for instance). Empty means
      /// the client's default, the one it shows with no vault open.
      /// </summary>
      string Language { get; set; }

      /// <summary>
      /// UI theme of this vault: an opaque code the client defines and reads.
      /// Empty means the client's default, the one it shows with no vault open.
      /// </summary>
      string Theme { get; set; }

      /// <summary>
      /// UI accent color of this vault: an opaque code the client defines and
      /// reads; a client treats a code it does not know as its default. Empty
      /// means the client's default, the one it shows with no vault open.
      /// </summary>
      string Accent { get; set; }
   }
}
