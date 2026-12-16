using Upsilon.Apps.Passkey.Interfaces.Enums;

namespace Upsilon.Apps.Passkey.Interfaces.Models
{
   public interface IAccount : IItem
   {
      IService Service { get; }

      string Label { get; set; }

      string Notes { get; set; }

      /// <summary>
      /// Typed logins, emails, or other identifiers for this account.
      /// </summary>
      IEnumerable<IIdentifier> Identifiers { get; set; }

      string Password { get; set; }

      /// <summary>
      /// Dated password history (newest kept according to settings).
      /// </summary>
      Dictionary<DateTime, string> Passwords { get; }

      /// <summary>Largest <see cref="PasswordUpdateReminderDelay"/>, in months (100 years).</summary>
      const int MaxPasswordUpdateReminderDelay = 1200;

      /// <summary>
      /// Months before a password-update reminder; <c>0</c> means never.
      /// </summary>
      /// <exception cref="ArgumentOutOfRangeException">
      /// Set to a negative value or above <see cref="MaxPasswordUpdateReminderDelay"/>.
      /// </exception>
      int PasswordUpdateReminderDelay { get; set; }

      AccountOption Options { get; set; }
   }
}
