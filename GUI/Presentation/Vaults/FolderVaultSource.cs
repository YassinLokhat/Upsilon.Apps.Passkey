using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>
   /// A vault kept in a folder of the user. Core works on a private, encrypted copy, and the
   /// folder is written at each write-back. The copy goes with the source, unless the folder
   /// still lacks something it holds. Built by <see cref="FolderVaults"/>. Its methods run in
   /// the session's queue, on a worker thread: a folder can take seconds to answer.
   /// </summary>
   internal sealed class FolderVaultSource : IVaultSource
   {
      private readonly FolderVaults _vaults;
      private readonly string _folder;
      private readonly string _fileName;
      private readonly bool _isNew;

      // Damaged copies of earlier sessions: the login tells that their changes are lost.
      private readonly List<WorkingCopy> _damaged = [];

      private WorkingCopy? _copy;

      // The file the user knows the session works in: a conflict copy only once they were told.
      private string _knownFile;
      private bool _wasSent;

      // The folder lacks something the copy holds: why, or only new lines of the activity log.
      private Exception? _failure;
      private bool _isPostponed;

      // The version of the folder was changed elsewhere after the last save of the session: told once.
      private bool _isSuperseded;
      private bool _isReleased;

      // Someone else's version that became a conflict copy: the last one seen, and the one to tell.
      private string? _knownOther;
      private string? _untoldOther;

      /// <summary>Reads nothing: the folder is not asked before the checkout.</summary>
      /// <param name="isNew">Core creates the vault: the folder must not have one of that name yet.</param>
      public FolderVaultSource(FolderVaults vaults, string folder, string fileName, bool isNew)
      {
         _vaults = vaults;
         _folder = folder;
         _fileName = fileName;
         _isNew = isNew;
         _knownFile = fileName;
      }

      public string WorkingPath => _checkedOut.VaultPath;

      public string DisplayName => NameText.Show(_copy?.Record?.FileName ?? _fileName);

      // The mark (U+200E) keeps the folder first when both names are written right to left.
      public string Location => _copy?.Record is { } record ? $"{NameText.Show(record.FolderName)} /\u200E {DisplayName}" : DisplayName;

      public bool IsWorkingCopy => true;

      public string? ConflictLabel { get; private set; }

      public string? TakeOtherLabel()
      {
         string? label = _untoldOther;
         _untoldOther = null;
         return label;
      }

      public Task<VaultCheckoutResult> CheckoutAsync(CancellationToken cancellationToken = default)
         => Task.Run(_checkOut, cancellationToken);

      public Task<VaultWriteBackResult> WriteBackAsync(CancellationToken cancellationToken = default)
         => Task.Run(_writeBack, cancellationToken);

      public Task<bool> DeleteAsync(CancellationToken cancellationToken = default)
         => Task.Run(_delete, cancellationToken);

      public Task<bool> RenameAsync(string newFileName, CancellationToken cancellationToken = default)
         => Task.Run(() => _rename(newFileName), cancellationToken);

      public async ValueTask DisposeAsync() => await Task.Run(_release).ConfigureAwait(false);

      private WorkingCopy _checkedOut
         => _copy ?? throw new InvalidOperationException("The vault has no working copy before its checkout.");

      private VaultCheckoutResult _checkOut()
      {
         if (!FolderNames.IsUsable(_fileName))
         {
            throw new VaultFolderException(VaultFolderIssue.Failed);
         }

         if (_isNew)
         {
            // Nothing goes to the folder before Core has created the vault: a creation that
            // fails or is cancelled leaves it as it was.
            _copy = _vaults.CheckOut(new VaultRecord(_folder, _vaults.Folders.GetDisplayName(_folder), _fileName, _fileName), vault: null);
            return VaultCheckoutResult.Fresh;
         }

         VaultCheckoutResult result = _recover();

         // Always the folder's version: what a private copy held was just sent there.
         string name = _find();
         byte[]? bytes = _vaults.Folders.Read(_folder, name, FolderWriter.MaxVaultBytes);
         if (bytes is null || VaultFingerprint.TryRead(bytes) is not { } content)
         {
            throw new CorruptedSourceException("The file of the folder is not a complete vault.");
         }

         _knownFile = name;
         VaultRecord record = new(_folder, _vaults.Folders.GetDisplayName(_folder), name, name, content);

         // Lines of the activity log that the folder still refuses: the session goes on from
         // them, or each session would leave one more copy that waits.
         WorkingCopy? waiting = _vaults.GetClosedCopies().FirstOrDefault(copy => FolderVaults.IsOf(copy, _folder, _fileName) && _isLongerLog(copy, content));
         _copy = _vaults.CheckOut(record, waiting?.ReadVault() ?? bytes);
         if (waiting is not null)
         {
            _isPostponed = true;
            _untoldOther = FolderVaults.OtherLabelOf(waiting) ?? _untoldOther;
            waiting.TryDrop();
         }

         return result;
      }

      // The same version of the vault, with nothing more than new lines in its activity log.
      private static bool _isLongerLog(WorkingCopy copy, VaultFingerprint content)
         => copy.Record is { Sending: null } record
            && record.Base?.Content == content.Content
            && copy.ReadVault() is { } vault
            && VaultFingerprint.TryRead(vault)?.Edits == content.Edits;

      // Sends what a session left behind: the app was stopped, or the folder refused its last
      // write. The vault does not open while changes to it cannot be sent: they would be
      // missing from it.
      private VaultCheckoutResult _recover()
      {
         VaultCheckoutResult result = VaultCheckoutResult.Fresh;
         foreach (WorkingCopy copy in _vaults.GetClosedCopies().Where(copy => FolderVaults.IsOf(copy, _folder, _fileName)))
         {
            bool hasEdits = copy.HasEdits();
            (VaultWriteBackResult sent, string? conflict, string? other) = _vaults.SendClosed(copy);
            _untoldOther = other ?? _untoldOther;

            // The conflict copy can be the very vault that is being opened.
            if (conflict is not null && !FolderNames.AreSame(copy.Record!.FileName, _fileName))
            {
               ConflictLabel = conflict;
               result = VaultCheckoutResult.StaleCopyKeptAsConflict;
            }

            if (sent == VaultWriteBackResult.WorkingCopyDamaged)
            {
               _damaged.Add(copy);
            }
            else if (hasEdits
               && result == VaultCheckoutResult.Fresh
               && sent is VaultWriteBackResult.Written or VaultWriteBackResult.Restored or VaultWriteBackResult.Conflict)
            {
               result = VaultCheckoutResult.RecoveredLocalChanges;
            }
         }

         return _damaged.Count == 0 ? result : VaultCheckoutResult.LocalChangesLost;
      }

      private string _find()
      {
         IReadOnlyList<string> names = _vaults.Folders.List(_folder);
         if (FolderWriter.Find(names, _fileName) is { } name)
         {
            return name;
         }

         if (_vaults.Writer.FindCompletePart(_folder, names, _fileName) is { } part
            && _vaults.Writer.TryRename(_folder, part, _fileName))
         {
            _vaults.Writer.TrySync(_folder, _fileName);
            return _fileName;
         }

         throw new VaultFolderException(VaultFolderIssue.NotFound);
      }

      private VaultWriteBackResult _writeBack()
      {
         WorkingCopy copy = _checkedOut;
         _noteSent();
         SendResult sent;
         try
         {
            sent = _vaults.Writer.Send(copy, isOpen: true);
            _failure = null;
            _isPostponed = sent == SendResult.Postponed;
         }
         catch (Exception ex)
         {
            _failure = ex;
            throw;
         }
         finally
         {
            _noteOther(copy);
         }

         // From the record, not from the result: the conflict copy may be the work of an
         // earlier call that failed at its last step, and the user has not been told.
         string file = copy.Record!.FileName;
         string? conflict = FolderNames.AreSame(file, _knownFile) ? null : FolderNames.ConflictLabel(file);
         _knownFile = file;
         ConflictLabel = conflict ?? ConflictLabel;

         // Whoever saved something during the session does not expect another version there.
         bool isNews = sent == SendResult.Superseded && copy.Record.Proof is not null && !_isSuperseded;
         _isSuperseded = sent == SendResult.Superseded;
         return isNews && conflict is null
            ? VaultWriteBackResult.SourceChanged
            : FolderVaults.ToWriteBack(sent, conflict);
      }

      private void _noteOther(WorkingCopy copy)
      {
         string? other = FolderVaults.OtherLabelOf(copy);
         if (other != _knownOther)
         {
            _knownOther = other;
            _untoldOther = other;
         }
      }

      // Core did open the vault, so the login told what was lost. When it does not, the user
      // is only told why, and the damaged copies wait for the next opening.
      private void _noteSent()
      {
         _wasSent = true;
         foreach (WorkingCopy copy in _damaged)
         {
            copy.TryDrop();
         }

         _damaged.Clear();
      }

      private bool _delete()
      {
         WorkingCopy copy = _checkedOut;
         InvalidOperationException refusal = new("The working copy goes first: it may hold what the folder lacks.");

         // Until it is known to be gone: the release then leaves it where it is.
         _failure ??= refusal;
         if (copy.ReadVault() is not null)
         {
            throw refusal;
         }

         ConflictLabel = null;
         try
         {
            // What was being sent goes too.
            if (!_settle(copy))
            {
               ConflictLabel = FolderNames.ConflictLabel(copy.Record!.FileName);
               return false;
            }

            VaultRecord record = copy.Record!;
            IReadOnlyList<string> names = _vaults.Folders.List(_folder);
            string? name = FolderWriter.Find(names, record.FileName);
            if (name is not null && !_isKnownVersion(name, record))
            {
               return false;
            }

            // Those first: a write that did not finish stands for a vault that is missing.
            if (!names.Where(x => FolderNames.IsPartOf(x, record.FileName)).All(part => _vaults.Writer.TryDelete(_folder, part)))
            {
               throw new VaultFolderException(VaultFolderIssue.Failed);
            }

            if (name is not null)
            {
               _vaults.Folders.Delete(_folder, name);
            }

            return true;
         }
         finally
         {
            // The vault it held is deleted: nothing is left to send, whatever the folder did.
            _failure = null;
            _isPostponed = false;
            _noteSent();
         }
      }

      // Finishes what was being sent. Not when another file took the name of the vault, and
      // ours became a conflict copy: that is not the file the user means.
      private bool _settle(WorkingCopy copy)
      {
         try
         {
            _ = _vaults.Writer.Settle(copy, hasPrivateCopy: true);
         }
         finally
         {
            _noteOther(copy);
         }

         return FolderNames.AreSame(copy.Record!.FileName, _knownFile);
      }

      // Someone else can have put another version there since the last write.
      private bool _isKnownVersion(string name, VaultRecord record)
         => _vaults.Writer.Holds(_folder, name, record.Base?.Content);

      private bool _rename(string newFileName)
      {
         WorkingCopy copy = _checkedOut;
         if (!_settle(copy))
         {
            return false;
         }

         VaultRecord record = copy.Record!;
         IReadOnlyList<string> names = _vaults.Folders.List(_folder);
         if (!FolderNames.IsUsable(newFileName)
            || FolderWriter.Find(names, newFileName) is not null
            || FolderWriter.Find(names, record.FileName) is not { } name
            || !_isKnownVersion(name, record))
         {
            return false;
         }

         // Noted first, as any write is: the app can be stopped before it notes the result.
         copy.Save(record with { NewName = newFileName });
         if (!_vaults.Writer.TryRename(_folder, name, newFileName))
         {
            copy.Save(record);
            return false;
         }

         _vaults.Writer.TrySync(_folder, newFileName);
         copy.Save(record with { FileName = newFileName });
         _knownFile = newFileName;
         return true;
      }

      private void _release()
      {
         if (_copy is not { } copy || _isReleased)
         {
            return;
         }

         _isReleased = true;
         _vaults.Release(copy, _failure);
         if (_failure is not null || _isPostponed)
         {
            // Sent later.
            return;
         }

         try
         {
            // Kept too when it holds changes that nobody tried to write. A new vault that was
            // never written back was not created.
            if (_wasSent || copy.Record?.Base is null || !copy.HasEdits())
            {
               copy.Drop();
            }
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            // What stays is compared with the folder, then deleted, at the next start.
            AppServices.Log.Warn($"A working copy could not be deleted: {ErrorText.ForLog(ex)}");
         }
      }
   }
}
