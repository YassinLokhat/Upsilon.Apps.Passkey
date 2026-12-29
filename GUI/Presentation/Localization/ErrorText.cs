using System.Globalization;
using System.Text;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Localization
{
   /// <summary>
   /// Fixed, localized reasons for user-facing errors. Exception messages may
   /// embed paths, SAF URIs or account names, so they are never displayed.
   /// </summary>
   internal static class ErrorText
   {
      public static string Describe(Exception exception)
      {
         ArgumentNullException.ThrowIfNull(exception);

         return exception switch
         {
            VaultFolderException { Issue: VaultFolderIssue.AccessLost } => Strings.Error_FolderAccessLost,
            VaultFolderException { Issue: VaultFolderIssue.NotFound } => Strings.Error_VaultNotInFolder,
            VaultFolderException => Strings.Error_FolderUnreachable,
            VaultFullException => Strings.Error_VaultFull,
            ExternalVaultReplacedException => Strings.Error_VaultReplaced,
            UnauthorizedAccessException => Strings.Error_AccessDenied,
            CorruptedSourceException or NullValueException => Strings.Error_InvalidVault,
            IOException => Strings.Error_FileAccess,
            _ => Strings.Error_Unexpected,
         };
      }

      /// <summary>Log-safe description: exception type and HResult only.</summary>
      public static string ForLog(Exception exception)
      {
         ArgumentNullException.ThrowIfNull(exception);
         return $"{exception.GetType().Name} (0x{exception.HResult:X8})";
      }

      /// <summary>
      /// Log-safe description of an error nobody expected: <see cref="ForLog"/> and the stack, for
      /// the exception and for its causes. Never a message.
      /// </summary>
      public static string TraceForLog(Exception exception)
      {
         ArgumentNullException.ThrowIfNull(exception);

         StringBuilder trace = new();
         for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
         {
            _ = trace.Append(trace.Length == 0 ? string.Empty : Environment.NewLine)
               .Append(CultureInfo.InvariantCulture, $"{ForLog(cause)}{Environment.NewLine}{cause.StackTrace}");
         }

         return trace.ToString();
      }
   }
}
