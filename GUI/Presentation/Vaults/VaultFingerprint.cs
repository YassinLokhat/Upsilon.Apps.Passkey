using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>
   /// Tells two versions of a vault apart without opening them.
   /// </summary>
   /// <param name="Content">Changes with any byte of the file.</param>
   /// <param name="Edits">
   /// Changes with anything but the activity log. Opening then closing a vault always adds
   /// lines to that log: two versions with the same edits hold the same data.
   /// </param>
   /// <param name="LastLine">
   /// What tells the versions made from this one (<see cref="VaultLog"/>). Empty when its log
   /// cannot be read.
   /// </param>
   internal sealed record VaultFingerprint(string Content, string Edits, string LastLine)
   {
      private const string HEADER_ENTRY = "header";
      private const string DATABASE_ENTRY = "database";
      private const string AUTOSAVE_ENTRY = "autosave";

      // Core's own limits (ResourceBudgets, not visible here).
      private const int MAX_HEADER_BYTES = 4 * 1024;
      private const int MAX_ENTRY_BYTES = 128 * 1024 * 1024;

      private const int END_RECORD_BYTES = 22;
      private const uint END_RECORD_SIGNATURE = 0x06054b50;
      private const int MAX_LIST_BYTES = 4 * 1024;

      private static readonly string[] _entries = [HEADER_ENTRY, DATABASE_ENTRY, VaultLog.EntryName];

      private static readonly uint[] _crcTable = [.. Enumerable.Range(0, 256).Select(_crcOf)];

      /// <summary>
      /// <c>null</c> when <paramref name="vault"/> is not a complete vault: not an archive with
      /// the entries Core writes, cut at any byte, or with an entry that no longer matches its
      /// checksum. Nothing is decrypted: only Core can tell whether the entries are genuine.
      /// </summary>
      public static VaultFingerprint? TryRead(byte[] vault)
      {
         ArgumentNullException.ThrowIfNull(vault);

         if (!_hasShortList(vault))
         {
            return null;
         }

         try
         {
            using ZipArchive archive = new(new MemoryStream(vault, writable: false), ZipArchiveMode.Read);
            ZipArchiveEntry[] entries = [.. archive.Entries.OrderBy(static entry => entry.FullName, StringComparer.Ordinal)];
            if (!_isVault([.. entries.Select(static entry => entry.FullName)]))
            {
               return null;
            }

            using IncrementalHash edits = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            return entries.All(entry => _isIntact(entry, entry.FullName == VaultLog.EntryName ? null : edits))
               ? new VaultFingerprint(
                  HashOf(vault),
                  Convert.ToHexStringLower(edits.GetHashAndReset()),
                  VaultLog.ReadLastLine(archive.GetEntry(VaultLog.EntryName)!))
               : null;
         }
         catch (Exception ex)
            when (ex is InvalidDataException
            or IOException
            or ArgumentException
            or NotSupportedException)
         {
            return null;
         }
      }

      /// <summary>What <see cref="Content"/> is for these bytes.</summary>
      public static string HashOf(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

      // An archive ends with the list of its entries, then with a record that says where that
      // list is. Checked before the archive is read: a forged file of a few MB can list a
      // million entries, and reading them would take all the memory of a phone.
      private static bool _hasShortList(ReadOnlySpan<byte> vault)
      {
         if (vault.Length < END_RECORD_BYTES)
         {
            return false;
         }

         ReadOnlySpan<byte> end = vault[^END_RECORD_BYTES..];
         ushort disk = BinaryPrimitives.ReadUInt16LittleEndian(end[4..]);
         ushort count = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
         uint listBytes = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]);
         uint listStart = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);

         return BinaryPrimitives.ReadUInt32LittleEndian(end) == END_RECORD_SIGNATURE
            && disk == 0
            && count <= _entries.Length + 1
            && listBytes <= MAX_LIST_BYTES
            && (long)listStart + listBytes + END_RECORD_BYTES == vault.Length;
      }

      // Each entry once, the autosave being the only one that may be missing, and nothing else.
      private static bool _isVault(string[] names)
         => _entries.All(names.Contains)
            && names.Length == _entries.Length + (names.Contains(AUTOSAVE_ENTRY) ? 1 : 0);

      // .NET does not compare what it reads with the checksum of the entry: a byte changed by
      // the storage would go unnoticed.
      private static bool _isIntact(ZipArchiveEntry entry, IncrementalHash? edits)
      {
         if (entry.Length > (entry.FullName == HEADER_ENTRY ? MAX_HEADER_BYTES : MAX_ENTRY_BYTES))
         {
            return false;
         }

         edits?.AppendData(Encoding.UTF8.GetBytes($"{entry.FullName}\n{entry.Length}\n"));

         using Stream content = entry.Open();
         byte[] buffer = new byte[64 * 1024];
         long length = 0;
         uint crc = uint.MaxValue;
         int read;
         while (length <= entry.Length && (read = content.Read(buffer)) > 0)
         {
            length += read;
            foreach (byte value in buffer.AsSpan(0, read))
            {
               crc = _crcTable[(byte)(crc ^ value)] ^ (crc >> 8);
            }

            edits?.AppendData(buffer, 0, read);
         }

         return length == entry.Length && ~crc == entry.Crc32;
      }

      private static uint _crcOf(int value)
      {
         uint crc = (uint)value;
         for (int bit = 0; bit < 8; bit++)
         {
            crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
         }

         return crc;
      }
   }
}
