namespace Upsilon.Apps.Passkey.Interfaces.Models
{
   /// <summary>
   /// Settings stored in a vault: timeouts, history retention, the alerts to
   /// notify and the UI language, theme and accent.
   /// </summary>
   /// <remarks>
   /// The numeric settings accept <c>0</c> (the feature is off) up to their
   /// <c>Max*</c> constant; their setters throw
   /// <see cref="ArgumentOutOfRangeException"/> outside that range. A vault
   /// file holding a value out of range is brought back within it at login.
   /// </remarks>
   public interface ISettings
   {
      /// <summary>Largest <see cref="LogoutTimeout"/>, in minutes (one day).</summary>
      const int MaxLogoutTimeout = 1440;

      /// <summary>Largest <see cref="CleaningClipboardTimeout"/>, in seconds (one hour).</summary>
      const int MaxCleaningClipboardTimeout = 3600;

      /// <summary>Largest <see cref="ShowPasswordDelay"/>, in milliseconds (one hour).</summary>
      const int MaxShowPasswordDelay = 3_600_000;

      /// <summary>Largest <see cref="NumberOfOldPasswordToKeep"/>.</summary>
      const int MaxNumberOfOldPasswordToKeep = 1000;

      /// <summary>Largest <see cref="NumberOfMonthActivitiesToKeep"/>, in months (100 years).</summary>
      const int MaxNumberOfMonthActivitiesToKeep = 1200;

      /// <summary>Minutes of inactivity before auto-logout (<c>0</c> = never).</summary>
      /// <exception cref="ArgumentOutOfRangeException">
      /// Set to a negative value or above <see cref="MaxLogoutTimeout"/>.
      /// </exception>
      int LogoutTimeout { get; set; }

      /// <summary>Seconds to keep a copied secret on the clipboard (<c>0</c> = never cleaned).</summary>
      /// <exception cref="ArgumentOutOfRangeException">
      /// Set to a negative value or above <see cref="MaxCleaningClipboardTimeout"/>.
      /// </exception>
      int CleaningClipboardTimeout { get; set; }

      /// <summary>
      /// Milliseconds to keep a QR-code window open (<c>0</c> = until dismissed).
      /// Named historically for password reveal; the WPF client uses it for QR display.
      /// </summary>
      /// <exception cref="ArgumentOutOfRangeException">
      /// Set to a negative value or above <see cref="MaxShowPasswordDelay"/>.
      /// </exception>
      int ShowPasswordDelay { get; set; }

      /// <summary>Max dated entries kept in password history (<c>0</c> = keep all).</summary>
      /// <exception cref="ArgumentOutOfRangeException">
      /// Set to a negative value or above <see cref="MaxNumberOfOldPasswordToKeep"/>.
      /// </exception>
      int NumberOfOldPasswordToKeep { get; set; }

      /// <summary>Months of activity history to retain (<c>0</c> = keep all).</summary>
      /// <exception cref="ArgumentOutOfRangeException">
      /// Set to a negative value or above <see cref="MaxNumberOfMonthActivitiesToKeep"/>.
      /// </exception>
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
