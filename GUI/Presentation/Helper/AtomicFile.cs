using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Helper
{
   /// <summary>
   /// Replaces a small file in one step: whatever stops the app, the file holds its old
   /// content or the new one, never a part of it.
   /// </summary>
   internal static class AtomicFile
   {
      private const int REPLACE_ATTEMPTS = 8;
      private const int FIRST_RETRY_DELAY_MS = 5;

      /// <summary>
      /// Writes a sibling <c>.tmp</c> file, then gives it the name <paramref name="path"/>.
      /// A <c>.tmp</c> left by an interrupted write is overwritten by the next one.
      /// </summary>
      public static void Write(string path, byte[] content)
      {
         ArgumentException.ThrowIfNullOrWhiteSpace(path);
         ArgumentNullException.ThrowIfNull(content);

         string temporary = $"{path}.tmp";
         using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.WriteThrough))
         {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
         }

         bool isReplaced = false;
         try
         {
            _replace(temporary, path);
            isReplaced = true;
         }
         finally
         {
            if (!isReplaced)
            {
               _tryDelete(temporary);
            }
         }
      }

      // On Windows, an antivirus or an indexer that looks at either file makes the
      // replace fail for a few milliseconds.
      private static void _replace(string temporary, string path)
      {
         int delay = FIRST_RETRY_DELAY_MS;
         for (int attempt = 1; ; attempt++)
         {
            try
            {
               File.Move(temporary, path, overwrite: true);
               return;
            }
            catch (Exception ex)
               when (attempt < REPLACE_ATTEMPTS
               && ex is IOException or UnauthorizedAccessException)
            {
               Thread.Sleep(delay);
               delay *= 2;
            }
         }
      }

      private static void _tryDelete(string temporary)
      {
         try
         {
            File.Delete(temporary);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"A temporary file stays until the next write: {ErrorText.ForLog(ex)}");
         }
      }
   }
}
