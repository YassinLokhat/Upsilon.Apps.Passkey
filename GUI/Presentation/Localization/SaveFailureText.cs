using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Localization
{
   /// <summary>What to tell the user when an open vault could not be saved.</summary>
   internal static class SaveFailureText
   {
      /// <summary>
      /// Whether <paramref name="exception"/> is one that <see cref="IDatabase.Save"/> announces.
      /// Left alone, it would end an Android app.
      /// </summary>
      public static bool IsExpected(Exception exception)
         => exception is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or InvalidDataException
            or CorruptedSourceException
            or NullValueException;

      /// <summary>The whole message. The end of the session, when that is what stopped the save, wins over the rest.</summary>
      public static string Describe(IDatabase database, Exception exception)
      {
         ArgumentNullException.ThrowIfNull(database);

         if (database.User is null)
         {
            return Strings.Msg_SessionEndedBeforeSave;
         }

         // Saving again never works on a replaced file: this text says what to do.
         return exception is ExternalVaultReplacedException
            ? Strings.Msg_VaultReplacedExternally
            : Strings.Format(nameof(Strings.Msg_SaveFailed), DescribeReason(exception));
      }

      /// <summary>Only the reason, fit for the middle of a sentence.</summary>
      public static string DescribeReason(Exception exception)
         => exception is InvalidDataException ? Strings.Error_InvalidVault : ErrorText.Describe(exception);
   }
}
