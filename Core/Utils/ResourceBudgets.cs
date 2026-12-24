using System.Text;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Documented size / count ceilings for untrusted local files (.pku ZIP,
   /// import JSON/CSV, activity decrypt). Prevents zip bombs and oversized
   /// allocations from forged inputs (UPK-001).
   /// </summary>
   internal static class ResourceBudgets
   {
      // Checked when an archive is written too: whatever a session writes, the
      // next one reads. A save stops at the first ceiling. The room above it is
      // for what a session writes around its saves, the activity log and the
      // unsaved changes: a full vault still opens, and its log can be shortened.
      internal const long MaxSavedArchiveBytes = 64L * 1024 * 1024;
      internal const long MaxArchiveBytes = 72L * 1024 * 1024;

      // More than an archive of MaxArchiveBytes can hold: encrypted content does
      // not compress, and an activity entry is mostly that. Only the content of
      // the database or of the autosave could go further, so its size is checked
      // when it is written too.
      internal const long MaxEntryStoredBytes = 128L * 1024 * 1024;
      internal const long MaxEntryDecodedBytes = 128L * 1024 * 1024;
      internal const int MaxActivityEntries = 250_000;

      // The header holds the key derivation settings, a few hundred bytes. It is
      // neither encrypted nor sealed, and each write copies it: a longer one would
      // take the room of the rest, and nothing would tell.
      internal const long MaxHeaderStoredBytes = 4L * 1024;

      internal const long MaxImportFileBytes = 64L * 1024 * 1024;
      internal const int MaxZipEntries = 4;

      internal static readonly HashSet<string> AllowedZipEntryNames = new(StringComparer.Ordinal)
      {
         "header",
         "database",
         "autosave",
         "activity",
      };

      internal static bool IsAllowedZipEntryName(string name)
         => AllowedZipEntryNames.Contains(name);

      /// <summary>The most bytes that an entry of the archive may take.</summary>
      internal static long GetMaxStoredBytes(string entryName)
         => entryName == "header" ? MaxHeaderStoredBytes : MaxEntryStoredBytes;

      /// <summary>
      /// Copies from <paramref name="input"/> to <paramref name="output"/> and
      /// throws <see cref="InvalidDataException"/> if more than
      /// <paramref name="limit"/> bytes are transferred.
      /// </summary>
      internal static void CopyBounded(Stream input, Stream output, long limit)
      {
         byte[] buffer = new byte[81920];
         long total = 0;
         int read;
         while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
         {
            total += read;
            if (total > limit)
            {
               throw new InvalidDataException($"Stream exceeds the maximum of {limit} bytes.");
            }

            output.Write(buffer, 0, read);
         }
      }

      /// <summary>
      /// Reads a stream into a UTF-8 string with a hard byte ceiling.
      /// Uses <see cref="StreamReader"/> so a leading UTF-8 BOM (written by
      /// <c>Encoding.UTF8</c> <see cref="StreamWriter"/>) is stripped — raw
      /// <c>GetString</c> would leave U+FEFF and break Base64 payloads.
      /// </summary>
      internal static string ReadUtf8Bounded(Stream input, long limit)
      {
         using MemoryStream buffer = new();
         CopyBounded(input, buffer, limit);
         buffer.Position = 0;
         using StreamReader reader = new(buffer, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
         return reader.ReadToEnd();
      }
   }
}
