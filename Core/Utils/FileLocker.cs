using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Exclusive owner of a <c>.pku</c> ZIP: session-long handle, atomic replace
   /// on write, JSON → GZip → (optional onion) per entry. All public methods
   /// take the re-entrant <c>_gate</c>.
   /// </summary>
   internal sealed class FileLocker : IDisposable
   {
      internal string FilePath { get; private set; }
      private FileStream? _stream;
      /// <summary>
      /// Sibling exclusive handle (<c>*.pku.lock</c>). Windows <see cref="FileShare"/>
      /// already blocks a second ReadWrite open of the .pku; on Linux those share
      /// flags are advisory, so this lock file enforces the single-writer session.
      /// </summary>
      private FileStream? _sessionLock;
      private readonly ICryptographyCenter _cryptographicCenter;
      private readonly ISerializationCenter _serializationCenter;

      // Path metadata after the last successful open/commit. Used to detect an
      // external replace (sync client) before we overwrite the path atomically.
      private long _lastKnownLength;
      private DateTime _lastKnownWriteTimeUtc;

      // Serializes every public operation so two threads (e.g. a save and the
      // session-timeout timer) cannot touch the archive at the same time. The
      // lock is re-entrant, which matches how nested call paths reach the file.
      private readonly System.Threading.Lock _gate = new();

      // The .pku is held open for the whole lifetime of this locker: there is
      // never an unlocked window between *logical* operations during which
      // another process could grab a write handle — except for the brief
      // close/reopen inside _commitArchiveAtomically, which swaps a fully
      // written sibling temp file into place. FileShare.Read lets other
      // processes open the file for reading (backups, antivirus, inspection)
      // while denying concurrent writers. FileShare.Delete lets the atomic
      // replace succeed even when a reader still holds a handle that allowed
      // deletion (common on Windows with scanners). A sibling .pku.lock with
      // FileShare.None enforces that single-writer contract on Linux as well.
      private const FileShare SHARE_MODE = FileShare.Read | FileShare.Delete;

      // Windows antivirus / search indexers often open a just-closed .pku for
      // a few milliseconds; File.Move(overwrite) then fails with
      // UnauthorizedAccessException or IOException (HRESULT 0x80070005). Retry
      // with short backoff — the same strategy used by the .NET SDK tooling.
      private const int REPLACE_MAX_ATTEMPTS = 16;
      private static readonly TimeSpan _replaceInitialDelay = TimeSpan.FromMilliseconds(5);

      internal FileLocker(ICryptographyCenter cryptographicCenter, ISerializationCenter serializationCenter, string filePath, FileMode fileMode = FileMode.Open)
      {
         FilePath = filePath;

         _cryptographicCenter = cryptographicCenter;
         _serializationCenter = serializationCenter;

         // Acquire the exclusive session lock before opening the archive so two
         // concurrent Open attempts cannot both pass the .pku share check on Linux.
         _sessionLock = _openSessionLock(FilePath);
         try
         {
            _stream = new FileStream(FilePath, fileMode, FileAccess.ReadWrite, SHARE_MODE);
            _rememberPathIdentity();
         }
         catch
         {
            _releaseSessionLock();
            throw;
         }
      }

      private void _rememberPathIdentity()
      {
         FileInfo info = new(FilePath);
         _lastKnownLength = info.Exists ? info.Length : 0;
         _lastKnownWriteTimeUtc = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
      }

      /// <summary>
      /// Fails when the path no longer matches the file this session last wrote
      /// or opened (typical after a sync client delete+recreate).
      /// </summary>
      private void _ensurePathStillOurs()
      {
         FileInfo info = new(FilePath);
         if (!info.Exists)
         {
            throw new ExternalVaultReplacedException(
               $"Vault file '{FilePath}' is missing; it was likely replaced or deleted externally.");
         }

         _ensureStillOurs(info);
      }

      private void _ensureStillOurs(FileInfo info)
      {
         if (info.Length != _lastKnownLength
             || info.LastWriteTimeUtc != _lastKnownWriteTimeUtc)
         {
            throw new ExternalVaultReplacedException(
               $"Vault file '{FilePath}' changed on disk while the session was open (external replace).");
         }
      }

      private static string _sessionLockPath(string filePath) => $"{filePath}.lock";

      private static FileStream _openSessionLock(string filePath)
         => new(_sessionLockPath(filePath), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

      // The session's handle. While the session lock is held, a missing handle is
      // reopened, provided the file is still the one this session wrote: a replace
      // leaves none when the reopen that follows is refused (by a scanner), and so
      // does a refused deletion.
      private FileStream _stream2
      {
         get
         {
            if (_stream is null)
            {
               ObjectDisposedException.ThrowIf(_sessionLock is null, this);

               _ensurePathStillOurs();
               _stream = _openExistingWithRetries(FilePath);
            }

            return _stream;
         }
      }

      /// <exception cref="CorruptedSourceException">The archive or the entry is damaged, or the entry is missing.</exception>
      internal T Open<T>(string fileEntry, string[] passkeys) where T : notnull
      {
         lock (_gate)
         {
            string content = _readContent(fileEntry, passkeys);

            try
            {
               return content.DeserializeTo<T>(_serializationCenter);
            }
            catch (Exception ex) when (ex is JsonException or NullValueException)
            {
               throw new CorruptedSourceException($"Vault entry '{fileEntry}' could not be read.", ex);
            }
         }
      }

      internal T Open<T>(string fileEntry) where T : notnull => Open<T>(fileEntry, []);

      internal void Save<T>(T obj, string fileEntry, string[] passkeys) where T : notnull
      {
         lock (_gate)
         {
            _writeContent(obj.SerializeWith(_serializationCenter), fileEntry, passkeys);
         }
      }

      internal void Save<T>(T obj, string fileEntry) where T : notnull => Save(obj, fileEntry, []);

      /// <summary>
      /// Writes or removes several entries in one atomic replace of the archive:
      /// a reader, or the next session after a crash, finds either all of them
      /// changed or none. An entry whose <see cref="ArchiveEntry.Json"/> is
      /// <see langword="null"/> is removed.
      /// </summary>
      /// <exception cref="VaultFullException">The next read would refuse the result for its size: nothing is written.</exception>
      /// <exception cref="ArgumentException">An entry name is not allowed, or is given twice.</exception>
      /// <exception cref="InvalidOperationException">The database or the autosave is given without a key.</exception>
      internal void Commit(IEnumerable<ArchiveEntry> entries)
      {
         lock (_gate)
         {
            Dictionary<string, string?> payloads = new(StringComparer.Ordinal);

            foreach (ArchiveEntry entry in entries)
            {
               _ensureAllowedEntryName(entry.FileEntry);
               payloads.Add(entry.FileEntry, entry.Json is null ? null : _seal(entry.FileEntry, entry.Json, entry.Passkeys));
            }

            _commitPayloads(payloads);
         }
      }

      /// <summary>
      /// Deletes the vault file and ends this session on it. When the file cannot
      /// be deleted (held by another program, or in a folder that refuses it),
      /// throws and keeps the session lock: the session goes on, and the next use
      /// reopens the file. Same when another program has put its own file there: that
      /// one is not ours to delete. A file that is already gone needs nothing more.
      /// </summary>
      /// <exception cref="ExternalVaultReplacedException">Another file has the name of the vault.</exception>
      internal void Delete()
      {
         lock (_gate)
         {
            string path = FilePath;
            FileInfo info = new(path);
            bool isThere = info.Exists;
            if (isThere)
            {
               _ensureStillOurs(info);
            }

            _releaseStream();

            if (isThere)
            {
               File.Delete(path);
            }

            _releaseSessionLock();
            _tryDeleteSessionLockFile(path);
         }
      }

      internal void Delete(string fileEntry)
      {
         lock (_gate)
         {
            if (_stream2.Length == 0
               || !_entryExists(fileEntry))
            {
               return;
            }

            _commitPayloads(new Dictionary<string, string?>(StringComparer.Ordinal) { [fileEntry] = null });
         }
      }

      internal bool Exists(string fileEntry)
      {
         lock (_gate)
         {
            // An empty file (just created, not yet written) is not a valid zip
            // yet, so it cannot contain any entry.
            return _stream2.Length != 0 && _entryExists(fileEntry);
         }
      }

      public void Dispose()
      {
         lock (_gate)
         {
            string path = FilePath;
            _releaseStream();
            _releaseSessionLock();
            _tryDeleteSessionLockFile(path);
            FilePath = string.Empty;
         }
      }

      private void _releaseStream()
      {
         if (_stream is null)
         {
            return;
         }

         _stream.Dispose();
         _stream = null;
      }

      private void _releaseSessionLock()
      {
         if (_sessionLock is null)
         {
            return;
         }

         _sessionLock.Dispose();
         _sessionLock = null;
      }

      private static void _tryDeleteSessionLockFile(string filePath)
      {
         if (string.IsNullOrEmpty(filePath))
         {
            return;
         }

         string lockPath = _sessionLockPath(filePath);
         try
         {
            if (File.Exists(lockPath))
            {
               File.Delete(lockPath);
            }
         }
         catch (Exception ex)
            when (ex is IOException
            or UnauthorizedAccessException
            or DirectoryNotFoundException)
         {
            System.Diagnostics.Trace.TraceWarning($"Failed to delete session lock '{lockPath}': {ex.Message}");
         }
      }

      private ZipArchive _openArchive(ZipArchiveMode mode)
      {
         _ensureArchiveSizeWithinBudget();
         _stream2.Position = 0;
         ZipArchive archive;
         try
         {
            archive = new(_stream2, mode, leaveOpen: true, Encoding.UTF8);

            // The list of the entries is only read here.
            if (mode == ZipArchiveMode.Read)
            {
               _ = archive.Entries;
            }
         }
         catch (InvalidDataException ex)
         {
            throw new CorruptedSourceException("Vault file is not a valid archive.", ex);
         }

         if (mode == ZipArchiveMode.Read
            && _stream2.Length > 0)
         {
            _ensureZipEntriesWithinBudget(archive);
         }

         return archive;
      }

      private void _ensureArchiveSizeWithinBudget()
      {
         if (_stream2.Length > ResourceBudgets.MaxArchiveBytes)
         {
            throw new CorruptedSourceException(
               $"Vault archive exceeds the maximum of {ResourceBudgets.MaxArchiveBytes} bytes.");
         }
      }

      private static void _ensureZipEntriesWithinBudget(ZipArchive archive)
      {
         if (archive.Entries.Count > ResourceBudgets.MaxZipEntries)
         {
            throw new CorruptedSourceException(
               $"Vault archive has {archive.Entries.Count} entries; at most {ResourceBudgets.MaxZipEntries} are allowed.");
         }

         foreach (ZipArchiveEntry entry in archive.Entries)
         {
            if (!ResourceBudgets.IsAllowedZipEntryName(entry.FullName))
            {
               throw new CorruptedSourceException(
                  $"Vault archive contains unexpected entry '{entry.FullName}'.");
            }

            long maxBytes = ResourceBudgets.GetMaxStoredBytes(entry.FullName);

            if (entry.CompressedLength > maxBytes
               || entry.Length > maxBytes)
            {
               throw new CorruptedSourceException(
                  $"Vault entry '{entry.FullName}' exceeds the maximum stored size.");
            }
         }
      }

      private static void _ensureAllowedEntryName(string fileEntry)
      {
         if (!ResourceBudgets.IsAllowedZipEntryName(fileEntry))
         {
            throw new ArgumentException(
               $"ZIP entry name '{fileEntry}' is not an allowed vault entry.",
               nameof(fileEntry));
         }
      }

      private bool _entryExists(string fileEntry)
      {
         using ZipArchive archive = _openArchive(ZipArchiveMode.Read);
         return archive.GetEntry(fileEntry) is not null;
      }

      private static string _compressString(string text)
      {
         byte[] bytes = Encoding.UTF8.GetBytes(text);
         if (bytes.LongLength > ResourceBudgets.MaxEntryDecodedBytes)
         {
            throw new VaultFullException(
               $"Vault entry would exceed the maximum of {ResourceBudgets.MaxEntryDecodedBytes} bytes.");
         }

         using MemoryStream msi = new(bytes);
         using MemoryStream mso = new();
         using (GZipStream gs = new(mso, CompressionLevel.SmallestSize))
         {
            msi.CopyTo(gs);
         }
         return Convert.ToBase64String(mso.ToArray());
      }

      private static string _decompressString(string compressedText)
      {
         try
         {
            return _decompressStringCore(compressedText);
         }
         catch (Exception ex)
            when (ex is ArgumentException
            or ArgumentNullException
            or FormatException
            or NotSupportedException
            or FormatException
            or ObjectDisposedException
            or IOException
            or InvalidDataException
            or DecoderFallbackException)
         {
            throw new CorruptedSourceException("Compressed payload could not be decoded.", ex);
         }
      }

      // Shared GZip/Base64 decode without mapping failures to a domain exception;
      // keyed reads need to distinguish "onion not finished yet" from corruption.
      private static string _decompressStringCore(string compressedText)
      {
         if (compressedText.Length > ResourceBudgets.MaxEntryStoredBytes)
         {
            throw new InvalidDataException(
               $"Compressed payload exceeds the maximum of {ResourceBudgets.MaxEntryStoredBytes} bytes.");
         }

         byte[] bytes = Convert.FromBase64String(compressedText);
         if (bytes.LongLength > ResourceBudgets.MaxEntryStoredBytes)
         {
            throw new InvalidDataException(
               $"Decoded payload exceeds the maximum of {ResourceBudgets.MaxEntryStoredBytes} bytes.");
         }

         using MemoryStream msi = new(bytes);
         using MemoryStream mso = new();
         try
         {
            using GZipStream gs = new(msi, CompressionMode.Decompress);
            ResourceBudgets.CopyBounded(gs, mso, ResourceBudgets.MaxEntryDecodedBytes);
         }
         catch (InvalidDataException ex) when (ex.Message.Contains("exceeds the maximum", StringComparison.Ordinal))
         {
            // Size ceiling from CopyBounded — not a progressive-login soft miss.
            throw new CorruptedSourceException("Decompressed payload exceeds size limits.", ex);
         }

         return Encoding.UTF8.GetString(mso.ToArray());
      }

      private string _readContent(string fileEntry, string[] passkeys)
      {
         _ensureAllowedEntryName(fileEntry);

         using ZipArchive archive = _openArchive(ZipArchiveMode.Read);

         ZipArchiveEntry zipEntry = archive.GetEntry(fileEntry)
            ?? throw new CorruptedSourceException($"Vault archive has no '{fileEntry}' entry.");

         string content;
         try
         {
            using Stream stream = zipEntry.Open();
            content = ResourceBudgets.ReadUtf8Bounded(stream, ResourceBudgets.MaxEntryStoredBytes);
         }
         catch (InvalidDataException ex)
         {
            throw new CorruptedSourceException($"Vault entry '{fileEntry}' is damaged.", ex);
         }

         // Inverse of write: decrypt (when keyed) then decompress. Compression
         // runs on plaintext so GZip actually shrinks JSON; ciphertext would not.
         if (passkeys.Length == 0)
         {
            return _decompressString(content);
         }

         string decrypted = _cryptographicCenter.DecryptSymmetrically(content, passkeys);

         try
         {
            return _decompressStringCore(decrypted);
         }
         catch (Exception ex)
            when (ex is ArgumentException
            or ArgumentNullException
            or FormatException
            or NotSupportedException
            or FormatException
            or ObjectDisposedException
            or IOException
            or InvalidDataException
            or DecoderFallbackException)
         {
            // Layers peeled cleanly but the payload is not valid gzip yet: either
            // more passkeys are required (progressive login) or the inner bytes
            // are junk. Login treats this as a soft miss; outer AEAD failures
            // already surfaced as CorruptedSourceException / WrongPasswordException.
            // Oversized decoded payloads throw CorruptedSourceException from
            // _decompressStringCore and are not converted here.
            throw new IncompleteOnionException("Decrypted payload is not a finished vault entry yet.", ex);
         }
      }

      private void _writeContent(string content, string fileEntry, string[] passkeys)
      {
         _ensureAllowedEntryName(fileEntry);
         _commitPayloads(new Dictionary<string, string?>(StringComparer.Ordinal) { [fileEntry] = _seal(fileEntry, content, passkeys) });
      }

      private const string ACTIVITY_ENTRY = "activity";
      private const string DATABASE_ENTRY = "database";

      // The only entries written without a key: the stretching parameters, read
      // before any key exists, and the activity log, whose records are already
      // encrypted one by one with the vault's public key.
      private static readonly HashSet<string> _keylessEntries = new(StringComparer.Ordinal)
      {
         "header",
         ACTIVITY_ENTRY,
      };

      // Compress-then-encrypt: GZip the JSON first, then (optionally) wrap
      // the compressed payload in the symmetric onion. Encrypting first
      // would leave GZip with high-entropy input and almost no size gain.
      private string _seal(string fileEntry, string content, string[] passkeys)
      {
         // Closing a vault drops its keys: a write that comes after that would
         // otherwise store the user's data compressed, but not encrypted.
         if (passkeys.Length == 0
            && !_keylessEntries.Contains(fileEntry))
         {
            throw new InvalidOperationException($"Vault entry '{fileEntry}' cannot be written without a key; a closed vault has none.");
         }

         string compressed = _compressString(content);
         return passkeys.Length != 0
            ? _cryptographicCenter.EncryptSymmetrically(compressed, passkeys)
            : compressed;
      }

      private void _commitPayloads(IReadOnlyDictionary<string, string?> payloads)
      {
         // Build the full updated archive off to the side, then swap it in
         // atomically. In-place ZipArchiveMode.Update on a live FileStream can
         // leave trailing garbage when the archive shrinks, and a crash mid-
         // rewrite can leave a half-updated .pku with no intact predecessor.
         byte[] updated;
         try
         {
            updated = _buildArchive(payloads);
         }
         catch (InvalidDataException ex)
         {
            throw new CorruptedSourceException("A vault entry is damaged and cannot be copied.", ex);
         }

         long maxBytes = payloads.Any(static x => x.Key == DATABASE_ENTRY)
            ? ResourceBudgets.MaxSavedArchiveBytes
            : ResourceBudgets.MaxArchiveBytes;

         if (updated.LongLength > maxBytes)
         {
            throw new VaultFullException($"Vault archive would exceed the maximum of {maxBytes} bytes.");
         }

         // A refused write that only adds to the activity log, or only removes an
         // entry, leaves no copy: the vault file already holds everything else, and
         // the copy would still open with the current passkeys once they have
         // changed.
         bool keepCopy = payloads.Any(static x => x.Value is not null && x.Key != ACTIVITY_ENTRY);
         _commitArchiveAtomically(updated, keepCopy);
      }

      // Each payload adds or replaces its entry, in place when the entry
      // exists; a null payload omits (deletes) it. Other existing entries are
      // copied through unchanged.
      private byte[] _buildArchive(IReadOnlyDictionary<string, string?> payloads)
      {
         HashSet<string> written = new(StringComparer.Ordinal);

         using MemoryStream output = new();

         using (ZipArchive outArchive = new(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8))
         {
            if (_stream2.Length > 0)
            {
               _stream2.Position = 0;
               using ZipArchive inArchive = new(_stream2, ZipArchiveMode.Read, leaveOpen: true, Encoding.UTF8);

               foreach (ZipArchiveEntry entry in inArchive.Entries)
               {
                  if (payloads.TryGetValue(entry.FullName, out string? payload))
                  {
                     if (payload is not null
                        && written.Add(entry.FullName))
                     {
                        _writeZipEntry(outArchive, entry.FullName, payload);
                     }

                     continue;
                  }

                  if (!ResourceBudgets.IsAllowedZipEntryName(entry.FullName))
                  {
                     throw new CorruptedSourceException(
                        $"Vault archive contains unexpected entry '{entry.FullName}'.");
                  }

                  ZipArchiveEntry copy = outArchive.CreateEntry(entry.FullName);
                  using Stream source = entry.Open();
                  using Stream destination = copy.Open();
                  ResourceBudgets.CopyBounded(source, destination, ResourceBudgets.MaxEntryStoredBytes);
               }
            }

            foreach ((string fileEntry, string? payload) in payloads)
            {
               if (payload is not null
                  && written.Add(fileEntry))
               {
                  _writeZipEntry(outArchive, fileEntry, payload);
               }
            }
         }

         return output.ToArray();
      }

      private static readonly Encoding _utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

      private static void _writeZipEntry(ZipArchive archive, string fileEntry, string payload)
      {
         ZipArchiveEntry entry = archive.CreateEntry(fileEntry);
         using Stream stream = entry.Open();
         using StreamWriter writer = new(stream, _utf8NoBom);
         writer.Write(payload);
      }

      // Durability strategy: write the complete archive to a sibling temp file
      // (flushed to disk), release our handle, then File.Move(overwrite) so
      // readers either see the previous intact .pku or the new intact one —
      // never a torn ZipArchive.Update. The handle is reacquired immediately
      // afterwards, or at the next use when that is refused (see _stream2); the
      // unlocked window is only the replace itself. On Windows that window races
      // with AV/indexers, so the move is retried; if it still cannot replace,
      // the write fails (no in-place rewrite of the live .pku) and, with
      // keepCopy, the temp sibling is left for recovery.
      private void _commitArchiveAtomically(ReadOnlySpan<byte> archiveBytes, bool keepCopy)
      {
         _ensurePathStillOurs();

         string directory = Path.GetDirectoryName(FilePath) is { Length: > 0 } dir
            ? dir
            : ".";

         string tempPath = Path.Join(
            directory,
            $"{Path.GetFileName(FilePath)}.{Guid.NewGuid():N}.tmp");

         byte[] payload = archiveBytes.ToArray();
         bool keepTempForRecovery = false;

         try
         {
            using (FileStream temp = new(
               tempPath,
               FileMode.CreateNew,
               FileAccess.Write,
               FileShare.None,
               bufferSize: 64 * 1024,
               FileOptions.WriteThrough))
            {
               temp.Write(payload);
               temp.Flush(flushToDisk: true);
            }

            string path = FilePath;
            _releaseStream();

            bool replaced = _tryReplaceWithRetries(tempPath, path);

            if (replaced)
            {
               tempPath = string.Empty;
               _rememberPathIdentity();
            }
            else
            {
               keepTempForRecovery = keepCopy;
            }

            // The replace is done, or has failed, whatever happens here.
            try
            {
               _stream = _openExistingWithRetries(path);
            }
            catch (Exception ex)
               when (ex is IOException
               or UnauthorizedAccessException
               or SecurityException)
            {
               System.Diagnostics.Trace.TraceWarning(
                  $"Could not reopen '{path}' after an atomic replace: {ex}");
            }

            if (!replaced)
            {
               throw new IOException(keepCopy
                  ? $"Could not atomically replace '{path}' after retries. A complete archive was left at '{tempPath}'."
                  : $"Could not atomically replace '{path}' after retries.");
            }
         }
         finally
         {
            if (!keepTempForRecovery
               && tempPath.Length != 0
               && File.Exists(tempPath))
            {
               try
               {
                  File.Delete(tempPath);
               }
               catch (Exception ex)
                  when (ex is ArgumentException
                  or ArgumentNullException
                  or PathTooLongException
                  or DirectoryNotFoundException
                  or IOException
                  or UnauthorizedAccessException
                  or NotSupportedException
                  or SecurityException)
               {
                  System.Diagnostics.Trace.TraceWarning($"Failed to delete file '{tempPath}'");
               }
            }
         }
      }

      private static bool _tryReplaceWithRetries(string tempPath, string path)
      {
         TimeSpan delay = _replaceInitialDelay;
         Exception? lastFailure = null;

         for (int attempt = 1; attempt <= REPLACE_MAX_ATTEMPTS; attempt++)
         {
            try
            {
               File.Move(tempPath, path, overwrite: true);
               return true;
            }
            catch (Exception ex) when (_isTransientFileAccessFailure(ex))
            {
               lastFailure = ex;

               if (attempt == REPLACE_MAX_ATTEMPTS)
               {
                  break;
               }

               Thread.Sleep(delay);
               delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 200));
            }
         }

         System.Diagnostics.Trace.TraceWarning(
            $"File.Move('{tempPath}' → '{path}') failed after {REPLACE_MAX_ATTEMPTS} attempts: {lastFailure}");
         return false;
      }

      private static FileStream _openExistingWithRetries(string path)
      {
         TimeSpan delay = _replaceInitialDelay;
         Exception? lastFailure = null;

         for (int attempt = 1; attempt <= REPLACE_MAX_ATTEMPTS; attempt++)
         {
            try
            {
               return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, SHARE_MODE);
            }
            catch (Exception ex) when (attempt < REPLACE_MAX_ATTEMPTS && _isTransientFileAccessFailure(ex))
            {
               lastFailure = ex;
               Thread.Sleep(delay);
               delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 200));
            }
         }

         throw lastFailure
            ?? new IOException($"Could not reopen '{path}' after atomic replace.");
      }

      private static bool _isTransientFileAccessFailure(Exception ex) =>
         ex is UnauthorizedAccessException
            or IOException;
   }

   /// <summary>
   /// One entry of <see cref="FileLocker.Commit"/>: <paramref name="Json"/> (a
   /// serialized object) stored under <paramref name="FileEntry"/>, sealed with
   /// <paramref name="Passkeys"/> (none: not encrypted, which only the header
   /// and the activity log allow). A <see langword="null"/>
   /// <paramref name="Json"/> removes the entry.
   /// </summary>
   internal readonly record struct ArchiveEntry(string FileEntry, string? Json, string[] Passkeys);
}
