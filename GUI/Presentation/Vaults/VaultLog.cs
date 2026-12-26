using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>
   /// Tells, without opening them, that a version of a vault was made from another one. Core
   /// adds a line to the activity log at each opening and at each save, encrypts it with a key
   /// of its own, and copies the earlier lines as they are: a version that has the last line of
   /// another one was made from it.
   /// <para>
   /// The absence of that line proves nothing. Core encrypts a line again when the user has
   /// reviewed it, and all of them when it drops the oldest ones: the two versions then look
   /// unrelated, and the app keeps both.
   /// </para>
   /// <para>
   /// Nor is its presence a proof against someone who can write to the folder: they can put the
   /// newest log beside older data.
   /// </para>
   /// </summary>
   internal static class VaultLog
   {
      public const string EntryName = "activity";

      private const int BUFFER_BYTES = 64 * 1024;

      // Core's own limit (ResourceBudgets, not visible here).
      private const int MAX_LOG_BYTES = 128 * 1024 * 1024;

      // Two lines never share so many random characters. Nearly all of Core's have twice as many.
      private const int MIN_CHARACTERS = 32;

      // How Core stores the log: this list, newest first, in JSON, then GZip, then Base64.
      private static ReadOnlySpan<byte> _linesProperty => "ActivityList"u8;

      /// <summary>
      /// The longest run of letters and digits of the newest line: JSON writes these as they
      /// are, whatever it does of the others. Empty when the log is empty or cannot be read.
      /// </summary>
      public static string ReadLastLine(ZipArchiveEntry log)
      {
         ArgumentNullException.ThrowIfNull(log);

         try
         {
            using FromBase64Transform base64 = new();
            using Stream json = _open(log, base64);
            byte[] start = new byte[BUFFER_BYTES];
            int length = json.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            string characters = _longestRun(_firstLine(start.AsSpan(0, length)));
            return characters.Length >= MIN_CHARACTERS ? characters : string.Empty;
         }
         catch (Exception ex) when (_isUnreadable(ex))
         {
            return string.Empty;
         }
      }

      /// <summary>Whether the log of <paramref name="vault"/>, a complete one, has this line.</summary>
      /// <param name="line">What <see cref="ReadLastLine"/> returned. Empty, no log has it.</param>
      public static bool HasLine(byte[] vault, string? line)
      {
         ArgumentNullException.ThrowIfNull(vault);

         if (string.IsNullOrEmpty(line))
         {
            return false;
         }

         try
         {
            using ZipArchive archive = new(new MemoryStream(vault, writable: false), ZipArchiveMode.Read);
            using FromBase64Transform base64 = new();
            using Stream json = _open(archive.GetEntry(EntryName)!, base64);
            return _contains(json, Encoding.ASCII.GetBytes(line));
         }
         catch (Exception ex) when (_isUnreadable(ex))
         {
            return false;
         }
      }

      private static GZipStream _open(ZipArchiveEntry log, FromBase64Transform base64)
      {
         // The first releases of Core start the entry with a byte order mark.
         byte[] start = _startsWithMark(log) ? new byte[Encoding.UTF8.Preamble.Length] : [];
         Stream text = log.Open();
         text.ReadExactly(start);
         return new GZipStream(new CryptoStream(text, base64, CryptoStreamMode.Read), CompressionMode.Decompress);
      }

      private static bool _startsWithMark(ZipArchiveEntry log)
      {
         using Stream text = log.Open();
         byte[] start = new byte[Encoding.UTF8.Preamble.Length];
         return text.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length
            && Encoding.UTF8.Preamble.SequenceEqual(start);
      }

      // JSON text of the first line, or the beginning of it when it is longer than the buffer.
      private static ReadOnlySpan<byte> _firstLine(ReadOnlySpan<byte> json)
      {
         Utf8JsonReader reader = new(json, isFinalBlock: false, state: default);
         bool isInLines = false;
         while (reader.Read())
         {
            if (reader.TokenType == JsonTokenType.PropertyName)
            {
               // As it is written: a forged name can be one that is not even text.
               isInLines = reader.ValueSpan.SequenceEqual(_linesProperty);
            }
            else if (isInLines && reader.TokenType != JsonTokenType.StartArray)
            {
               return reader.TokenType == JsonTokenType.String ? reader.ValueSpan : [];
            }
         }

         return isInLines ? json[(int)reader.BytesConsumed..] : [];
      }

      private static string _longestRun(ReadOnlySpan<byte> json)
      {
         ReadOnlySpan<byte> longest = [];
         int start = 0;
         for (int i = 0; i < json.Length; i++)
         {
            if (json[i] == (byte)'\\')
            {
               // An escaped character: its code is not part of the line.
               i += i + 1 < json.Length && json[i + 1] == (byte)'u' ? 5 : 1;
               start = i + 1;
            }
            else if (!char.IsAsciiLetterOrDigit((char)json[i]))
            {
               start = i + 1;
            }
            else if (i + 1 - start > longest.Length)
            {
               longest = json[start..(i + 1)];
            }
         }

         return Encoding.ASCII.GetString(longest);
      }

      // Never the whole log in memory: a forged file of a few MB can hold gigabytes.
      private static bool _contains(Stream json, ReadOnlySpan<byte> line)
      {
         byte[] buffer = new byte[BUFFER_BYTES + line.Length];
         int kept = 0;
         int read;
         for (long total = 0; total <= MAX_LOG_BYTES && (read = json.Read(buffer.AsSpan(kept))) > 0; total += read)
         {
            int length = kept + read;
            if (buffer.AsSpan(0, length).IndexOf(line) >= 0)
            {
               return true;
            }

            // The line can be cut in two by the end of the buffer.
            kept = Math.Min(length, line.Length - 1);
            buffer.AsSpan(length - kept, kept).CopyTo(buffer);
         }

         return false;
      }

      private static bool _isUnreadable(Exception ex)
         => ex is IOException
            or InvalidDataException
            or FormatException
            or JsonException
            or CryptographicException
            or NotSupportedException;
   }
}
