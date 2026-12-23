using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Windows.ApplicationModel.DataTransfer;
using Clipboard = System.Windows.Clipboard;

namespace Upsilon.Apps.Passkey.GUI.WPF.Adapters
{
   /// <summary>
   /// Windows clipboard: writes with the formats that keep a text out of the
   /// clipboard history, the cloud clipboard and clipboard monitors, clears a copy
   /// only while the clipboard still holds its text, and scrubs the WinRT history.
   /// WPF tries each call for about a second when another program holds the clipboard.
   /// </summary>
   internal sealed class WpfClipboardPlatform : IClipboardPlatform
   {
      private const string EXCLUDE_FORMAT = "ExcludeClipboardContentFromMonitorProcessing";
      private const string HISTORY_FORMAT = "CanIncludeInClipboardHistory";
      private const string CLOUD_FORMAT = "CanUploadToCloudClipboard";

      // On the app's copies only, whatever its value: tells one that cannot be read for
      // now from a text of someone else's.
      private const string OWN_FORMAT = "Upsilon.Apps.Passkey.Copy";

      // A zero DWORD ("not allowed"), as a stream: WPF writes a stream as raw bytes but
      // serializes a bool behind a header, which Windows would read as non-zero
      // ("allowed"). Never disposed: Windows can read it after Write returned.
      private static readonly MemoryStream _zero = new(new byte[sizeof(int)], writable: false);

      private readonly byte[] _digestKey = RandomNumberGenerator.GetBytes(HMACSHA256.HashSizeInBytes);

      /// <summary>
      /// Names the copy by a keyed digest of its text: the text itself is not kept,
      /// however long the clear is refused.
      /// </summary>
      public object? Write(string text, TimeSpan? clearAfter)
      {
         DataObject data = new();
         data.SetText(text);
         data.SetData(EXCLUDE_FORMAT, _zero);
         data.SetData(HISTORY_FORMAT, _zero);
         data.SetData(CLOUD_FORMAT, _zero);
         data.SetData(OWN_FORMAT, _zero);

         try
         {
            Clipboard.SetDataObject(data, copy: false);
         }
         catch (ExternalException ex)
         {
            Log.Error(ex, "Failed to write to clipboard");
            return null;
         }

         try
         {
            // Windows takes its own copy, which outlives the app.
            Clipboard.Flush();
         }
         catch (ExternalException ex)
         {
            // The text is on the clipboard all the same: it still has to be cleared.
            Log.Error(ex, "Failed to flush the clipboard");
         }

         return Digest(text);
      }

      public bool TryClear(object copy)
      {
         try
         {
            if (!Clipboard.ContainsText())
            {
               return true;
            }

            // Null when the text cannot be read for now; GetText would return an empty
            // string, which would pass for someone else's text. Ours is tried again. Not
            // someone else's: its program may no longer answer, and Windows waits for it
            // at each try.
            if (Clipboard.GetData(DataFormats.UnicodeText) is not string text)
            {
               return !Clipboard.ContainsData(OWN_FORMAT);
            }

            if (CryptographicOperations.FixedTimeEquals(Digest(text), (byte[])copy))
            {
               Clipboard.Clear();
            }

            return true;
         }
         catch (Exception ex) when (ex is ExternalException or ThreadStateException)
         {
            return false;
         }
      }

      public async Task<int> RemoveFromHistoryAsync(IReadOnlySet<string> texts, CancellationToken cancellationToken)
      {
         int removed = 0;

         ClipboardHistoryItemsResult history = await Windows.ApplicationModel.DataTransfer.Clipboard
            .GetHistoryItemsAsync()
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

         foreach (ClipboardHistoryItem item in history.Items)
         {
            cancellationToken.ThrowIfCancellationRequested();

            DataPackageView content = item.Content;
            if (!content.Contains(StandardDataFormats.Text))
            {
               continue;
            }

            string text = await content.GetTextAsync().AsTask(cancellationToken).ConfigureAwait(false);

            if (texts.Contains(text)
               && Windows.ApplicationModel.DataTransfer.Clipboard.DeleteItemFromHistory(item))
            {
               removed++;
            }
         }

         return removed;
      }

      /// <summary>
      /// What names a copy. A text ends at its first NUL on the clipboard: what follows is
      /// never read back, so it does not count.
      /// </summary>
      internal byte[] Digest(string text)
      {
         int end = text.IndexOf('\0', StringComparison.Ordinal);
         return HMACSHA256.HashData(_digestKey, MemoryMarshal.AsBytes(text.AsSpan(0, end < 0 ? text.Length : end)));
      }
   }
}
