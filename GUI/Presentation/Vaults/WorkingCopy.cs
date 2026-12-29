using System.Text.Json;
using System.Text.RegularExpressions;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>
   /// The private, encrypted copy of a vault that Core works on, since it needs a real path.
   /// One directory with a random name, which holds the vault and its
   /// <see cref="VaultRecord"/>. It lives as long as the vault is open, and longer only
   /// while the user's folder lacks something it holds.
   /// </summary>
   internal sealed partial class WorkingCopy
   {
      private const string RECORD_NAME = "origin.json";
      private const int READ_ATTEMPTS = 5;
      private static readonly TimeSpan _readRetryDelay = TimeSpan.FromMilliseconds(50);
      private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };

      private readonly string _directory;

      private WorkingCopy(string directory)
      {
         _directory = directory;
         Id = Path.GetFileName(directory);
         VaultPath = string.Empty;
      }

      /// <summary>
      /// Creates the directory. The record comes first: a vault without one would be offered
      /// to the user as unsent, while a record without a vault is simply dropped.
      /// </summary>
      /// <param name="vault"><c>null</c> for a new vault: Core creates the file.</param>
      public static WorkingCopy Create(string root, VaultRecord record, byte[]? vault)
      {
         ArgumentNullException.ThrowIfNull(record);

         WorkingCopy copy = new(Path.Join(root, $"{Guid.NewGuid():N}"));
         _ = Directory.CreateDirectory(copy._directory);
         bool created = false;
         try
         {
            copy.Save(record);
            if (vault is not null)
            {
               // In one step: an incomplete vault then always means a damaged one.
               AtomicFile.Write(copy.VaultPath, vault);
            }

            created = true;
            return copy;
         }
         finally
         {
            if (!created)
            {
               copy.TryDrop();
            }
         }
      }

      /// <summary>Every working copy on the device, those of the open vaults included.</summary>
      public static IReadOnlyList<WorkingCopy> Enumerate(string root)
         => !Directory.Exists(root)
            ? []
            : [.. Directory.EnumerateDirectories(root)
               .Where(static directory => _id().IsMatch(Path.GetFileName(directory)))
               .Select(_load)];

      /// <summary>Name of the directory: tells the working copies apart, says nothing of the vault.</summary>
      public string Id { get; }

      /// <summary>The file Core opens. Empty when the record cannot be read and no vault is there.</summary>
      public string VaultPath { get; private set; }

      /// <summary><c>null</c> when it cannot be read.</summary>
      public VaultRecord? Record { get; private set; }

      /// <summary>Replaces the record in one step.</summary>
      public void Save(VaultRecord record)
      {
         ArgumentNullException.ThrowIfNull(record);

         AtomicFile.Write(_recordPath, JsonSerializer.SerializeToUtf8Bytes(record, _json));
         Record = record;
         VaultPath = Path.Join(_directory, record.LocalName);
      }

      /// <summary>
      /// The vault as it is now, or <c>null</c> when there is none. Core may hold it open, or be
      /// replacing it: a reader gets the old file or the new one, complete, but Windows can
      /// refuse for a few milliseconds.
      /// </summary>
      public byte[]? ReadVault()
      {
         if (VaultPath.Length == 0)
         {
            return null;
         }

         for (int attempt = 1; ; attempt++)
         {
            try
            {
               using FileStream stream = new(VaultPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
               byte[] vault = new byte[stream.Length];
               stream.ReadExactly(vault);
               return vault;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
               return null;
            }
            catch (Exception ex)
               when (attempt < READ_ATTEMPTS
               && ex is IOException or UnauthorizedAccessException)
            {
               Thread.Sleep(_readRetryDelay);
            }
         }
      }

      /// <summary>
      /// Whether it holds something the folder lacks, as far as the record tells
      /// (<see cref="VaultRecord.IsAhead"/>). A new activity line is not worth keeping a private
      /// file for.
      /// </summary>
      public bool HasEdits()
         => ReadVault() is { } vault
            && VaultFingerprint.TryRead(vault) is { } mine
            && Record?.IsAhead(mine) != false;

      /// <summary>
      /// Whether the storage damaged the vault: it is there, and incomplete. A new vault that
      /// was never sent does not count, since Core may have been stopped as it created it.
      /// </summary>
      public bool IsDamaged()
         => Record is not { Base: null, Sending: null }
            && ReadVault() is { } vault
            && VaultFingerprint.TryRead(vault) is null;

      /// <summary>
      /// Deletes the vault, what Core left beside it, then the record, and at last the empty
      /// directory. Nothing else is touched.
      /// </summary>
      public void Drop()
      {
         if (!Directory.Exists(_directory))
         {
            return;
         }

         string[] files = VaultPath.Length == 0
            ? []
            : [VaultPath, $"{VaultPath}.tmp", $"{VaultPath}.lock", .. PathVaultSource.ReplaceLeftovers(VaultPath)];

         foreach (string file in files.Append($"{_recordPath}.tmp").Append(_recordPath))
         {
            File.Delete(file);
         }

         Directory.Delete(_directory);
      }

      /// <summary>
      /// The same, when nothing depends on it. What stays is compared with the folder, then
      /// deleted, at the next start.
      /// </summary>
      public void TryDrop()
      {
         try
         {
            Drop();
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"A working copy could not be deleted: {ErrorText.ForLog(ex)}");
         }
      }

      private string _recordPath => Path.Join(_directory, RECORD_NAME);

      private static WorkingCopy _load(string directory)
      {
         WorkingCopy copy = new(directory);
         copy.Record = copy._readRecord();
         copy.VaultPath = copy.Record is { } record
            ? Path.Join(directory, record.LocalName)
            : Directory.EnumerateFiles(directory).FirstOrDefault(static file => FolderNames.IsUsable(Path.GetFileName(file))) ?? string.Empty;
         return copy;
      }

      private VaultRecord? _readRecord()
      {
         try
         {
            VaultRecord? record = JsonSerializer.Deserialize<VaultRecord>(File.ReadAllBytes(_recordPath));
            return record is not null && _isValid(record) ? record : null;
         }
         catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
         {
            return null;
         }
      }

      // A member absent from the file is read as null, whatever its type says.
      private static bool _isValid(VaultRecord record)
         => !string.IsNullOrEmpty(record.Folder)
            && record.FolderName is not null
            && FolderNames.IsUsable(record.FileName)
            && FolderNames.IsUsable(record.LocalName)
            && (record.NewName is null || FolderNames.IsUsable(record.NewName))
            && (record.SetAside is null || FolderNames.IsUsable(record.SetAside))
            && record.Base is null or { Content: not null, Edits: not null, LastLine: not null }
            && record.Sending is null or { New: { Content: not null, Edits: not null, LastLine: not null }, Target: not null, Part: not null, Proof: not null };

      [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
      private static partial Regex _id();
   }
}
