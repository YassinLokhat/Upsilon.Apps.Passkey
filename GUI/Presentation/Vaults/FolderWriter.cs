using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>What became of a working copy sent to its folder.</summary>
   internal enum SendResult
   {
      /// <summary>There was nothing to send.</summary>
      Nothing = 0,

      /// <summary>The folder holds this version.</summary>
      Written = 1,

      /// <summary>The vault was missing: it was put back.</summary>
      Restored = 2,

      /// <summary>The folder's version was changed elsewhere, and lacks changes this one has: it was left alone, and this one put next to it.</summary>
      Conflict = 3,

      /// <summary>The folder's file is not a complete vault: it was left alone, and this version put next to it.</summary>
      Damaged = 4,

      /// <summary>The folder's version was changed elsewhere, and this one holds nothing more: nothing was written.</summary>
      Superseded = 5,

      /// <summary>The vault is no longer in the folder, and this version holds no change: it was not put back.</summary>
      Gone = 6,

      /// <summary>The folder failed, but only lines of the activity log wait: the working copy stays, for the next try.</summary>
      Postponed = 7,

      /// <summary>The working copy is damaged: what the folder lacks of it, if anything, is lost.</summary>
      Unreadable = 8,
   }

   /// <summary>
   /// Writes a working copy to the user's folder. Android has no way to replace a document
   /// in one step, so a save writes a new file, reads it back, then swaps the names:
   /// <code>
   /// X (new …).part   is created and read back
   /// X.pku            becomes X (previous …).pku
   /// X (new …).part   becomes X.pku
   /// X (previous …).pku is deleted
   /// </code>
   /// Four promises hold at every instant, wherever the app is stopped:
   /// <list type="number">
   /// <item>a file the app did not create is never written into, and only deleted once the
   /// folder holds a version that has all of it;</item>
   /// <item>every <c>.pku</c> of the folder is a complete vault;</item>
   /// <item>the newest changes stay in the private copy until the folder holds them, read back
   /// and synced, and still holds them when the session ends;</item>
   /// <item>a complete version that nothing replaces is never deleted: at worst it gets
   /// another name.</item>
   /// </list>
   /// It runs in the session's queue and never adds to it. Any failure of the folder is an
   /// <see cref="IOException"/>, and leaves the working copy and its record for the next try.
   /// </summary>
   internal sealed class FolderWriter(IVaultFolders folders, TimeProvider time)
   {
      /// <summary>The longest file Core opens (<c>ResourceBudgets.MaxArchiveBytes</c>, not visible here).</summary>
      public const int MaxVaultBytes = 72 * 1024 * 1024;

      // There is rarely more than one, and reading a forged one can take seconds.
      private const int MAX_PARTS_READ = 3;

      private readonly IVaultFolders _folders = folders ?? throw new ArgumentNullException(nameof(folders));
      private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

      /// <summary>
      /// Finishes or undoes an interrupted write, compares the folder with the working copy,
      /// then writes what the folder lacks.
      /// </summary>
      /// <param name="isOpen">Core has the vault open: it is expected to be there and complete.</param>
      public SendResult Send(WorkingCopy copy, bool isOpen)
      {
         ArgumentNullException.ThrowIfNull(copy);

         byte[]? bytes = copy.ReadVault();
         VaultFingerprint? mine = bytes is null ? null : VaultFingerprint.TryRead(bytes);
         if (isOpen && mine is null)
         {
            // Before anything in the folder is touched: Core may be deleting this vault.
            throw new IOException("The working copy of an open vault is missing or incomplete.");
         }

         try
         {
            return _send(copy, bytes, mine, isOpen);
         }
         catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException
            && (mine is null || copy.Record?.IsAhead(mine) == false))
         {
            _trySettle(copy, hasPrivateCopy: mine is not null);
            if (mine is not null && copy.Record?.IsAhead(mine) != false)
            {
               // Nothing of the vault is left there: more than its log waits.
               throw;
            }

            AppServices.Log.Warn($"The activity log of a vault waits for its folder: {ErrorText.ForLog(ex)}");
            return SendResult.Postponed;
         }
      }

      /// <summary>
      /// Finishes or undoes the write that the record says was in progress. Each step leads to
      /// another state this method knows, with the same record: being stopped here too changes nothing.
      /// </summary>
      /// <param name="hasPrivateCopy">The working copy still holds a complete vault: what was being sent can be sent again.</param>
      /// <returns>
      /// What the user must know of it: <see cref="SendResult.Restored"/> when someone had
      /// removed the vault, <see cref="SendResult.Damaged"/> when a damaged file took its name.
      /// Else <see cref="SendResult.Nothing"/>: the record tells a conflict copy, of this
      /// version (<see cref="VaultRecord.FileName"/>) or of another (<see cref="VaultRecord.SetAside"/>).
      /// </returns>
      public SendResult Settle(WorkingCopy copy, bool hasPrivateCopy)
      {
         ArgumentNullException.ThrowIfNull(copy);

         if (copy.Record is not { Sending: { } sending } record)
         {
            return SendResult.Nothing;
         }

         string folder = record.Folder;
         IReadOnlyList<string> names = _folders.List(folder);
         if (record.SetAside is { } setAside && Find(names, setAside) is null)
         {
            // The app was stopped before that version got its new name. Or its user dealt with it.
            record = record with { SetAside = null };
            copy.Save(record);
         }

         FolderFile? target = _look(folder, names, sending.Target, sending.Proof);
         FolderFile? previous = _look(folder, names, sending.Previous, sending.Proof);
         FolderFile? part = _look(folder, names, sending.Part, sending.Proof);

         // The version set aside is not the one that was compared: someone changed it just
         // before. It gets its name back, and the next comparison sees it.
         if (previous is not null
            && previous.Content != sending.Replaced
            && (target is null || target.Content == sending.New.Content))
         {
            if (target is not null)
            {
               if (part is not null)
               {
                  _clearPart(copy, part, sending.New);
               }

               _take(folder, target.Name, sending.Part);

               // Read again: it may have been changed since the first look.
               part = _see(folder, sending.Part);
            }

            _take(folder, previous.Name, sending.Target);
            target = previous with { Name = sending.Target };
            previous = null;
         }

         // A conflict copy is being written, maybe because the vault itself is damaged: the app
         // was stopped, or the folder failed, before that was told.
         SendResult news = !FolderNames.AreSame(sending.Target, record.FileName)
            && _look(folder, names, record.FileName, line: null) is { Vault: null }
            ? SendResult.Damaged
            : SendResult.Nothing;

         // Someone gave the vault another file while it had no name. Theirs keeps the name, and
         // this write goes on as a conflict copy. When it was not complete yet, the version set
         // aside becomes that copy: theirs does not replace it. Noted first, as any write is.
         if (previous is not null
            && previous.Content == sending.Replaced
            && target is not null
            && target.Edits != previous.Edits
            && !_hasAllOf(target, sending.New))
         {
            string name = _conflictName(folder, record.FileName);
            if (part?.Content == sending.New.Content)
            {
               sending = sending with { Target = name };
            }
            else
            {
               if (part is not null)
               {
                  _clearPart(copy, part, sending.New);
               }

               sending = new VaultSending(previous.Vault!, name, previous.Name, previous.Vault!.LastLine);
               (part, previous) = (previous, null);
            }

            copy.Save(copy.Record! with { Sending = sending });
            news = target.Vault is null ? SendResult.Damaged : news;
            target = null;
         }

         // The file that waits is complete, and the one that has the name of the vault lacks its
         // data. It becomes a conflict copy too when nothing would send it again. Either the
         // private copy is lost, or this write had no change: someone then replaced the version
         // it comes from, and the file can be all that is left of the vault.
         if (part?.Content == sending.New.Content
            && (!hasPrivateCopy || record.Base?.Edits == sending.New.Edits)
            && target is not null
            && !_hasAllOf(target, sending.New))
         {
            sending = sending with { Target = _conflictName(folder, record.FileName) };
            copy.Save(copy.Record! with { Sending = sending });
            news = target.Vault is null ? SendResult.Damaged : news;
            target = null;
         }

         // The vault has no file any more: the app was stopped between the two renames, or
         // someone removed it. It comes back in any case.
         bool isPutBack = false;
         if (target is null)
         {
            if (part?.Content == sending.New.Content)
            {
               _take(folder, part.Name, sending.Target);
               target = part with { Name = sending.Target };
               part = null;

               // The app leaves both between the two renames.
               isPutBack = previous is null;
            }
            else if (previous is not null)
            {
               _take(folder, previous.Name, sending.Target);
               target = previous with { Name = sending.Target };
               previous = null;

               // An unfinished one was cut by a power loss, and nobody removed anything.
               isPutBack = part is null;
            }

            // A new vault was not there before, nor was a conflict copy.
            isPutBack &= record.Base is not null && FolderNames.AreSame(sending.Target, record.FileName);
         }

         // The new version must survive a power cut before anything older goes.
         bool isThere = target is not null && _hasAllOf(target, sending.New);
         if (isThere)
         {
            _folders.Sync(folder, target!.Name);
         }

         if (part is not null)
         {
            if (isThere && part.Content == sending.New.Content)
            {
               _lookAgain(folder, target!);
            }

            _clearPart(copy, part, sending.New);
         }

         if (previous is not null)
         {
            bool isReplaced = isThere && previous.Content == sending.Replaced;
            bool hasSameData = previous.Vault is not null && previous.Edits == target?.Edits;
            _clearPrevious(copy, previous, isReplaced || hasSameData ? target : null);
         }

         // With the version that was set aside on the way, if any.
         record = copy.Record!;

         // With no change in it, the write may not have begun: the version it replaces has the
         // same data.
         copy.Save(isThere && target!.Content != sending.Replaced
            ? _afterSending(record, sending, target.Name)
            : record with
            {
               FileName = isThere ? target!.Name : record.FileName,

               // Nothing of the vault is left: even with no change in it, it has to be put back.
               Base = target is null && record.Base?.Edits == sending.New.Edits
                  ? record.Base with { Edits = string.Empty }
                  : record.Base,
               Sending = null,
            });
         return isPutBack ? SendResult.Restored : news;
      }

      /// <summary>The name of <paramref name="names"/> that is <paramref name="name"/>, else the one that only differs by its case.</summary>
      public static string? Find(IReadOnlyList<string> names, string name)
         => names.FirstOrDefault(x => x == name)
            ?? names.FirstOrDefault(x => FolderNames.AreSame(x, name));

      /// <summary>
      /// A name that is not among <paramref name="names"/>, whatever the clock says: a second
      /// can see two writes, and an hour come back.
      /// </summary>
      /// <param name="nameAt">The name for a given time.</param>
      public string FreeName(IReadOnlyList<string> names, Func<DateTimeOffset, string> nameAt)
      {
         ArgumentNullException.ThrowIfNull(nameAt);

         DateTimeOffset now = _time.GetLocalNow();
         string name;
         do
         {
            name = nameAt(now);
            now = now.AddSeconds(1);
         }
         while (Find(names, name) is not null);

         return name;
      }

      /// <summary>
      /// Creates a file with exactly this name and this content, read back, or throws. A
      /// creation that the folder interrupts leaves a file, for the caller to delete.
      /// </summary>
      /// <returns><c>false</c> when the name was taken meanwhile: that file is someone else's, and nothing is left.</returns>
      public bool TryCreate(string folder, string name, byte[] content)
      {
         string given = _folders.Create(folder, name, content);
         if (given != name)
         {
            _ = TryDelete(folder, given);
            return false;
         }

         if (_folders.Read(folder, name, MaxVaultBytes) is not { } written
            || !written.AsSpan().SequenceEqual(content))
         {
            // Deleted while it is known to be ours: later, it could pass for someone's vault.
            _ = TryDelete(folder, name);
            throw new VaultFolderException(VaultFolderIssue.Failed);
         }

         return true;
      }

      /// <summary>
      /// Renames a file, or changes nothing: Android gives another name when the one asked for
      /// is taken, and the file then takes its old name back.
      /// </summary>
      public bool TryRename(string folder, string name, string newName)
      {
         string given = _folders.Rename(folder, name, newName);
         bool isRenamed = given == newName;
         return isRenamed || _folders.Rename(folder, given, name) == name
            ? isRenamed
            : throw new VaultFolderException(VaultFolderIssue.Failed);
      }

      /// <summary>
      /// Deletes a file the app no longer needs. A refusal is only logged: what stays is a
      /// complete older version, or a file named as unfinished, and no reason to refuse the
      /// writes that follow.
      /// </summary>
      public bool TryDelete(string folder, string name)
      {
         try
         {
            _folders.Delete(folder, name);
            return true;
         }
         catch (VaultFolderException ex) when (ex.Issue == VaultFolderIssue.NotFound)
         {
            return true;
         }
         catch (VaultFolderException ex)
         {
            AppServices.Log.Warn($"A leftover of a vault write could not be deleted: {ErrorText.ForLog(ex)} ({ex.Issue})");
            return false;
         }
      }

      /// <summary>
      /// Syncs a file that already has its name. A refusal is only logged: what was asked is
      /// done, and nothing is deleted on the strength of it.
      /// </summary>
      public void TrySync(string folder, string name)
      {
         try
         {
            _folders.Sync(folder, name);
         }
         catch (VaultFolderException ex)
         {
            AppServices.Log.Warn($"A vault may not survive a power cut under its new name: {ErrorText.ForLog(ex)} ({ex.Issue})");
         }
      }

      /// <summary>Whether this file has this <see cref="VaultFingerprint.Content"/> now: someone else can have changed it since it was looked at.</summary>
      public bool Holds(string folder, string name, string? content)
         => _folders.Read(folder, name, MaxVaultBytes) is { } bytes
            && VaultFingerprint.HashOf(bytes) == content;

      /// <summary>
      /// The newest write of <paramref name="fileName"/> that did not finish but is a complete
      /// vault, or <c>null</c>. It stands for a vault that is missing: the app was stopped
      /// between the two renames, and what it knew of it is gone (reinstalled, another device).
      /// </summary>
      public string? FindCompletePart(string folder, IReadOnlyList<string> names, string fileName)
         => names
            .Where(name => FolderNames.IsPartOf(name, fileName))
            .OrderDescending(StringComparer.OrdinalIgnoreCase)
            .Take(MAX_PARTS_READ)
            .FirstOrDefault(name => _see(folder, name).Vault is not null);

      private SendResult _send(WorkingCopy copy, byte[]? bytes, VaultFingerprint? mine, bool isOpen)
      {
         bool isDamaged = mine is null && copy.IsDamaged();
         SendResult news = SendResult.Nothing;

         // Someone else can change the folder at any time. Once is bad luck, and starting
         // again deals with it; twice in a row, it is still being changed.
         for (int attempt = 0; attempt < 2; attempt++)
         {
            try
            {
               SendResult settled = Settle(copy, hasPrivateCopy: mine is not null);
               news = settled == SendResult.Nothing ? news : settled;
               if (bytes is null || mine is null)
               {
                  return isDamaged ? SendResult.Unreadable : SendResult.Nothing;
               }

               if (_compareAndWrite(copy, bytes, mine, isOpen) is { } result)
               {
                  return news != SendResult.Nothing && result is SendResult.Nothing or SendResult.Written ? news : result;
               }
            }
            catch (VaultFolderException ex) when (ex.Issue == VaultFolderIssue.NotFound)
            {
               AppServices.Log.Info("A file of a vault was removed while the vault was being written.");
            }
         }

         throw new VaultFolderException(VaultFolderIssue.Failed);
      }

      /// <summary>Compares both sides and writes. <c>null</c> when the folder changed meanwhile.</summary>
      private SendResult? _compareAndWrite(WorkingCopy copy, byte[] bytes, VaultFingerprint mine, bool isOpen)
      {
         VaultRecord record = copy.Record ?? throw new InvalidOperationException("A working copy without a record has no folder.");

         // Once the session has saved something, the folder is looked at even with nothing new
         // to write: someone may have put back an older version, or removed the vault.
         if (isOpen
            && record.Proof is null
            && record.Base?.Content == mine.Content)
         {
            return SendResult.Nothing;
         }

         // The line looked for in theirs: with changes to write, the one that will prove which
         // versions were made from this one; without, the one that proves theirs was.
         bool edited = record.Base?.Edits != mine.Edits;
         IReadOnlyList<string> names = _folders.List(record.Folder);
         if (record.NewName is { } newName)
         {
            // The app was stopped as it renamed the vault. Both names can be there: another
            // device may have put the old one back, or given the new one to another vault.
            bool isRenamed = Find(names, newName) is { } renamed
               && (Find(names, record.FileName) is null || _hasAllOf(_see(record.Folder, renamed, record.Proof), mine));
            record = record with { FileName = isRenamed ? newName : record.FileName, NewName = null };
            copy.Save(record);
         }

         FolderFile? theirs = _look(record.Folder, names, record.FileName, edited ? mine.LastLine : record.Proof);
         string proof = edited ? mine.LastLine : record.Proof ?? mine.LastLine;

         if (theirs is null)
         {
            // This session saved nothing, or it is over: whoever removed the vault meant to.
            if (!edited && (record.Proof is null || !isOpen))
            {
               return SendResult.Gone;
            }

            if (edited
               && record.Base is { } last
               && (last.LastLine == mine.LastLine || !VaultLog.HasLine(bytes, last.LastLine)))
            {
               // Not a line added since the version that was there: another one made from it,
               // which a sync client can still bring, would have it too.
               proof = string.Empty;
            }

            SendResult put = record.Base is null ? SendResult.Written : SendResult.Restored;
            return _place(copy, bytes, mine, names, record.FileName, replaced: null, proof) ? put : null;
         }

         if (theirs.Content == mine.Content)
         {
            copy.Save(record with { FileName = theirs.Name, Base = mine, Proof = edited ? proof : record.Proof });
            return SendResult.Written;
         }

         if (theirs.Vault is { } vault)
         {
            // Theirs is the version this one comes from, or only its activity log grew: the
            // vault was opened elsewhere, not changed.
            if (vault.Content == record.Base?.Content
               || (edited && vault.Edits == record.Base?.Edits))
            {
               if (edited && theirs.HasLine)
               {
                  // It would prove nothing.
                  proof = string.Empty;
               }
               else if (!edited)
               {
                  proof = record.Proof ?? vault.LastLine;
               }

               return _place(copy, bytes, mine, names, theirs.Name, vault.Content, proof) ? SendResult.Written : null;
            }

            if (vault.Edits == mine.Edits)
            {
               bool isProven = record.Proof is null || theirs.HasLine;
               copy.Save(record with
               {
                  FileName = theirs.Name,
                  Base = vault,
                  Proof = edited || !isProven ? vault.LastLine : record.Proof,
               });
               return SendResult.Nothing;
            }

            if (!edited && (record.Proof is null || theirs.HasLine))
            {
               return SendResult.Superseded;
            }
         }

         SendResult kept = theirs.Vault is null ? SendResult.Damaged : SendResult.Conflict;
         return _place(copy, bytes, mine, names, _conflictName(names, record.FileName), replaced: null, proof) ? kept : null;
      }

      /// <summary>
      /// Gives <paramref name="target"/> this content. <c>false</c> when someone else changed
      /// the folder meanwhile: the record still tells the write in progress, for <see cref="Settle"/>.
      /// </summary>
      /// <param name="names">Files of the folder.</param>
      /// <param name="replaced">Content of the version that has this name, or <c>null</c> when the name is free.</param>
      /// <param name="proof">See <see cref="VaultSending.Proof"/>.</param>
      private bool _place(WorkingCopy copy, byte[] bytes, VaultFingerprint mine, IReadOnlyList<string> names, string target, string? replaced, string proof)
      {
         VaultRecord record = copy.Record!;
         string folder = record.Folder;
         string part = FreeName(names, now => FolderNames.Part(target, now));
         string? previous = replaced is null ? null : FreeName(names, now => FolderNames.Previous(target, now));
         VaultSending sending = new(mine, target, part, proof, previous, replaced);
         copy.Save(record with { Sending = sending });

         if (!TryCreate(folder, part, bytes))
         {
            // The record must not name a file that is not ours.
            copy.Save(record);
            return false;
         }

         if (previous is not null && !TryRename(folder, target, previous))
         {
            return false;
         }

         // Nothing between the two renames: the vault has no name of its own meanwhile.
         if (!TryRename(folder, part, target))
         {
            return false;
         }

         _folders.Sync(folder, target);

         // The last look: after it, the version set aside is deleted, and the private copy too
         // when the session ends.
         if ((previous is not null && !Holds(folder, previous, replaced))
            || !Holds(folder, target, mine.Content))
         {
            return false;
         }

         if (previous is not null && !TryDelete(folder, previous))
         {
            // The record keeps the write in progress, so the next settle tries once more.
            return true;
         }

         copy.Save(_afterSending(record, sending, target));
         return true;
      }

      // New lines of the activity log are not something to look after: only what replaces
      // nothing, or has changes, needs a proof from now on.
      private static VaultRecord _afterSending(VaultRecord record, VaultSending sending, string fileName)
         => record with
         {
            FileName = fileName,
            Base = sending.New,
            Sending = null,
            Proof = sending.Previous is null || record.Base?.Edits != sending.New.Edits ? sending.Proof : record.Proof,
         };

      // What the folder refused does not stay there until the next try, if it lets go of it.
      private void _trySettle(WorkingCopy copy, bool hasPrivateCopy)
      {
         try
         {
            _ = Settle(copy, hasPrivateCopy);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"An interrupted vault write stays in its folder for now: {ErrorText.ForLog(ex)}");
         }
      }

      // It has the same data as the version being written, or was made from it.
      private static bool _hasAllOf(FolderFile file, VaultFingerprint version)
         => file.Edits == version.Edits || file.HasLine;

      // An interrupted write is deleted: the folder or the private copy has all of it. Another
      // vault under that name is someone's.
      private void _clearPart(WorkingCopy copy, FolderFile part, VaultFingerprint version)
      {
         if (part.Vault is not null && part.Content != version.Content)
         {
            _setAside(copy, part.Name);
         }
         else
         {
            _ = TryDelete(copy.Record!.Folder, part.Name);
         }
      }

      // The version set aside goes once the folder holds all of it elsewhere, and unless
      // someone changed it since it was looked at.
      private void _clearPrevious(WorkingCopy copy, FolderFile previous, FolderFile? newer)
      {
         string folder = copy.Record!.Folder;
         if (newer is not null && Holds(folder, previous.Name, previous.Content))
         {
            _lookAgain(folder, newer);
            _ = TryDelete(folder, previous.Name);
         }
         else
         {
            _setAside(copy, previous.Name);
         }
      }

      // Someone else's version, which nothing replaces, becomes a conflict copy. Noted first,
      // as any write is: the name of this vault does not change, so nothing else would tell it.
      private void _setAside(WorkingCopy copy, string name)
      {
         VaultRecord record = copy.Record!;
         string conflict = _conflictName(record.Folder, record.FileName);
         copy.Save(record with { SetAside = conflict });
         _take(record.Folder, name, conflict);
      }

      // Right before a complete version is deleted because this file has all of it: someone may
      // have replaced this one since it was read. The next attempt starts from what is there.
      private void _lookAgain(string folder, FolderFile file)
      {
         if (!Holds(folder, file.Name, file.Content))
         {
            throw new VaultFolderException(VaultFolderIssue.NotFound);
         }
      }

      private string _conflictName(string folder, string fileName)
         => _conflictName(_folders.List(folder), fileName);

      private string _conflictName(IReadOnlyList<string> names, string fileName)
         => FreeName(names, now => FolderNames.Conflict(fileName, now));

      private void _take(string folder, string name, string newName)
      {
         if (!TryRename(folder, name, newName))
         {
            throw new VaultFolderException(VaultFolderIssue.Failed);
         }
      }

      /// <summary>A file as it is now, or <c>null</c> when <paramref name="names"/> has none of this name.</summary>
      /// <param name="line">A line to look for in its activity log (<see cref="FolderFile.HasLine"/>).</param>
      private FolderFile? _look(string folder, IReadOnlyList<string> names, string? name, string? line)
         => name is not null && Find(names, name) is { } found ? _see(folder, found, line) : null;

      private FolderFile _see(string folder, string name, string? line = null)
      {
         if (_folders.Read(folder, name, MaxVaultBytes) is not { } bytes)
         {
            // Too long for a vault: there, but nothing the app ever wrote. Its name stands
            // for its content, which is like no other.
            return new FolderFile(name, name, Vault: null, HasLine: false);
         }

         return VaultFingerprint.TryRead(bytes) is { } vault
            ? new FolderFile(name, vault.Content, vault, VaultLog.HasLine(bytes, line))
            : new FolderFile(name, VaultFingerprint.HashOf(bytes), Vault: null, HasLine: false);
      }

      /// <summary>A file of the folder, as it was when it was read.</summary>
      /// <param name="Vault"><c>null</c> when the file is not a complete vault.</param>
      /// <param name="HasLine">Its activity log has the line that was looked for.</param>
      private sealed record FolderFile(string Name, string Content, VaultFingerprint? Vault, bool HasLine)
      {
         public string? Edits => Vault?.Edits;
      }
   }
}
