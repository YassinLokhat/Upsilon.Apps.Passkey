using System.Diagnostics;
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
      /// Log-safe description of an error nobody expected: <see cref="ForLog"/> and the calls that
      /// led to it, for the exception and for each of its causes. Never a message, so
      /// <see cref="Exception.StackTrace"/> is not read: that of a Java exception holds one.
      /// </summary>
      public static string TraceForLog(Exception exception)
      {
         ArgumentNullException.ThrowIfNull(exception);

         StringBuilder trace = new();
         _appendTrace(trace, exception);
         return trace.ToString().TrimEnd();
      }

      private static void _appendTrace(StringBuilder trace, Exception exception)
      {
         _ = trace.AppendLine(ForLog(exception));
         string calls = new StackTrace(exception, fNeedFileInfo: false).ToString().TrimEnd();
         if (calls.Length != 0)
         {
            _ = trace.AppendLine(calls);
         }

         if (exception is AggregateException several)
         {
            // InnerException is only the first of them.
            foreach (Exception cause in several.InnerExceptions)
            {
               _appendTrace(trace, cause);
            }
         }
         else if (exception.InnerException is { } cause)
         {
            _appendTrace(trace, cause);
         }
      }
   }
}
