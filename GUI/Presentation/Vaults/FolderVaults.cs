using System.Security.Cryptography;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>
   /// The vaults kept in folders the user picked, for hosts without file-system paths. The
   /// methods that touch a folder wait for their turn in the session's queue, then leave the
   /// caller's thread: never call them from an operation of that queue, which would wait for
   /// itself. They fail with an <see cref="IOException"/>, a <see cref="VaultFolderException"/>
   /// when the folder is what failed.
   /// </summary>
   internal sealed class FolderVaults : IVaultSourceFactory
   {
      // In no file name: FolderNames.IsUsable refuses control characters.
      private const char SEPARATOR = '\n';
      private const string CHECK_NAME = "vault check";

      private readonly string _workingDirectory;
      private readonly TimeProvider _time;

      // Only used in the session's queue, by one operation at a time.
      private readonly HashSet<string> _inUse = new(StringComparer.Ordinal);
      private readonly Dictionary<string, Exception> _failures = new(StringComparer.Ordinal);
      private bool _areUnusedGrantsGivenBack;

      /// <summary>One for the whole app: it knows which working copies are in use.</summary>
      /// <param name="workingDirectory">
      /// Private directory of the working copies. Neither backed up nor cleaned by the system:
      /// a copy can hold the only version of the last changes.
      /// </param>
      public FolderVaults(IVaultFolders folders, string workingDirectory, TimeProvider? time = null)
      {
         ArgumentNullException.ThrowIfNull(folders);
         ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

         Folders = folders;
         _workingDirectory = workingDirectory;
         _time = time ?? AppServices.Time;
         Writer = new FolderWriter(folders, _time);
      }

      internal IVaultFolders Folders { get; }

      internal FolderWriter Writer { get; }

      /// <summary>
      /// What became of the changes that an earlier run could not send, looked for by
      /// <see cref="SendUnsentAtStart"/>; <c>null</c> once told (<see cref="TryConsumeStartReport"/>).
      /// </summary>
      public Task<UnsentReport>? StartReport { get; private set; }

      public string Locate(string folder, string fileName) => $"{folder}{SEPARATOR}{fileName}";

      public Task<string> GetFolderLabelAsync(string folder, CancellationToken cancellationToken = default)
         => _runAsync(() => NameText.Show(Folders.GetDisplayName(folder)), cancellationToken);

      /// <summary>
      /// Whether the vault is in the folder, or would be back there as soon as it is opened: a
      /// private copy holds changes to it, or a write that was interrupted has to be finished.
      /// </summary>
      public Task<bool> ExistsAsync(string location, CancellationToken cancellationToken = default)
         => _runAsync(() => _exists(location), cancellationToken);

      public Task<IVaultSource> OpenAsync(string location, CancellationToken cancellationToken = default)
         => Task.FromResult<IVaultSource>(_newSource(location, isNew: false));

      public Task<IVaultSource> CreateAsync(string location, CancellationToken cancellationToken = default)
         => Task.FromResult<IVaultSource>(_newSource(location, isNew: true));

      /// <summary>File names of the vaults of a folder, sorted. Conflict copies are vaults like the others.</summary>
      public Task<IReadOnlyList<string>> ListVaultsAsync(string folder)
         => _runAsync<IReadOnlyList<string>>(() =>
            [.. Folders.List(folder).Where(FolderNames.IsUsable).Order(StringComparer.OrdinalIgnoreCase)]);

      /// <summary>
      /// Fails when a folder just picked cannot hold a vault: read-only, or it changes the
      /// names it is given. Goes through each step of a save with a small file, which is
      /// never a <c>.pku</c>.
      /// </summary>
      public Task CheckFolderAsync(string folder)
         => _runAsync(() =>
         {
            _checkFolder(folder);
            return true;
         });

      /// <summary>Copies a vault picked elsewhere into the folder. The picked file is only read.</summary>
      /// <returns><c>false</c> when the folder already has a file of that name.</returns>
      /// <exception cref="CorruptedSourceException"><paramref name="vault"/> is not a complete vault.</exception>
      /// <exception cref="ArgumentException">No vault can have this name (<see cref="FolderNames.IsUsable"/>).</exception>
      public Task<bool> AddAsync(string folder, string fileName, byte[] vault)
         => _runAsync(() => _add(folder, fileName, vault));

      /// <summary>
      /// The vaults whose last changes are not in their folder yet: the app was stopped, or
      /// the folder failed.
      /// </summary>
      /// <param name="send">
      /// Sends them first: only those that fail again are left. Without it, those that have
      /// failed since the app started.
      /// </param>
      public Task<UnsentReport> GetUnsentAsync(bool send)
         => _runAsync(() => _getUnsent(send));

      /// <summary>
      /// Sends to their folder the changes that an earlier run could not, without waiting for
      /// it. The login tells the result (<see cref="StartReport"/>). UI thread, once, before
      /// any vault opens.
      /// </summary>
      public void SendUnsentAtStart() => StartReport = GetUnsentAsync(send: true);

      /// <summary>
      /// Whether <paramref name="report"/> is still to be told. True once, on the UI thread: a
      /// login screen that goes away before it could tell it leaves it to the next one.
      /// </summary>
      public bool TryConsumeStartReport(Task<UnsentReport> report)
      {
         if (!ReferenceEquals(StartReport, report))
         {
            return false;
         }

         StartReport = null;
         return true;
      }

      /// <summary>
      /// Sends to another folder a vault that <see cref="GetUnsentAsync"/> left. The private
      /// copy is deleted once the new folder holds it.
      /// </summary>
      public Task<MoveReport> MoveUnsentAsync(string id, string folder)
         => _runAsync(() => _moveUnsent(id, folder));

      /// <summary>
      /// Whether the changes of this copy are for this vault. A damaged one is of the vault it
      /// was made from, even once what it was sending is a conflict copy: that is where its
      /// loss is told.
      /// </summary>
      internal static bool IsOf(WorkingCopy copy, string folder, string fileName)
         => copy.Record is { } record
            && record.Folder == folder
            && (FolderNames.AreSame(record.FileName, fileName)
               || (FolderNames.AreSame(record.LocalName, fileName) && copy.IsDamaged()));

      internal static VaultWriteBackResult ToWriteBack(SendResult sent, string? conflictLabel) => sent switch
      {
         SendResult.Damaged => VaultWriteBackResult.SourceDamaged,
         SendResult.Unreadable => VaultWriteBackResult.WorkingCopyDamaged,
         _ when conflictLabel is not null => VaultWriteBackResult.Conflict,
         SendResult.Written => VaultWriteBackResult.Written,
         SendResult.Restored => VaultWriteBackResult.Restored,
         SendResult.Gone => VaultWriteBackResult.SourceMissing,
         _ => VaultWriteBackResult.Skipped,
      };

      /// <summary>The working copies that no open vault uses.</summary>
      internal IReadOnlyList<WorkingCopy> GetClosedCopies()
         => [.. WorkingCopy.Enumerate(_workingDirectory).Where(copy => !_inUse.Contains(copy.Id))];

      internal WorkingCopy CheckOut(VaultRecord record, byte[]? vault)
      {
         WorkingCopy copy = WorkingCopy.Create(_workingDirectory, record, vault);
         _ = _inUse.Add(copy.Id);
         return copy;
      }

      /// <summary>The vault is closed: what is left of its working copy can be sent.</summary>
      /// <param name="failure">Why the folder lacks its last version, if it does.</param>
      internal void Release(WorkingCopy copy, Exception? failure)
      {
         _ = _inUse.Remove(copy.Id);
         if (failure is not null)
         {
            _remember(copy, failure);
         }
      }

      /// <summary>
      /// Sends a closed working copy to its folder, then deletes it. Fails when its changes
      /// cannot be sent. A copy that only has new lines of the activity log then stays, without
      /// a word, for the next time. A damaged one stays too: the caller deletes it once the
      /// user is told.
      /// </summary>
      /// <returns>
      /// <c>ConflictLabel</c> is set when its changes ended up in a conflict copy, even one made
      /// by the session that was stopped: whoever opens the vault does not find them there.
      /// <c>OtherLabel</c> is that of the conflict copy that holds someone else's version.
      /// </returns>
      internal (VaultWriteBackResult Result, string? ConflictLabel, string? OtherLabel) SendClosed(WorkingCopy copy)
      {
         string? fileName = copy.Record?.FileName;
         SendResult sent = Writer.Send(copy, isOpen: false);
         if (sent == SendResult.Postponed)
         {
            return (VaultWriteBackResult.Skipped, null, null);
         }

         string? conflict = _conflictOf(copy, fileName, sent);
         string? other = OtherLabelOf(copy);
         if (sent != SendResult.Unreadable)
         {
            copy.Drop();
         }

         _ = _failures.Remove(copy.Id);
         return (ToWriteBack(sent, conflict), conflict, other);
      }

      /// <summary>End of the name of the conflict copy that holds someone else's version (<see cref="VaultRecord.SetAside"/>), if any.</summary>
      internal static string? OtherLabelOf(WorkingCopy copy)
         => copy.Record?.SetAside is { } name ? FolderNames.ConflictLabel(name) : null;

      // With nothing to send, a conflict copy is only news when it was made just now, by
      // finishing a write that was interrupted. An earlier one was opened or removed elsewhere
      // since: its user knows it.
      private static string? _conflictOf(WorkingCopy copy, string? formerName, SendResult sent)
      {
         if (copy.Record is not { } record || FolderNames.AreSame(record.FileName, record.LocalName))
         {
            return null;
         }

         bool isOld = sent is SendResult.Nothing or SendResult.Superseded or SendResult.Gone
            && record.FileName == formerName;
         return isOld ? null : FolderNames.ConflictLabel(record.FileName);
      }

      private static Task<T> _runAsync<T>(Func<T> work, CancellationToken cancellationToken = default)
         => AppServices.Session.RunSourceOperationAsync(() => Task.Run(work, cancellationToken));

      private static (string Folder, string FileName) _split(string location)
      {
         ArgumentNullException.ThrowIfNull(location);

         int separator = location.LastIndexOf(SEPARATOR);
         return separator < 0
            ? throw new ArgumentException("Not an address given by this factory.", nameof(location))
            : (location[..separator], location[(separator + 1)..]);
      }

      private FolderVaultSource _newSource(string location, bool isNew)
      {
         (string folder, string fileName) = _split(location);
         return new FolderVaultSource(this, folder, fileName, isNew);
      }

      private bool _exists(string location)
      {
         (string folder, string fileName) = _split(location);
         if (WorkingCopy.Enumerate(_workingDirectory).Any(copy =>
            IsOf(copy, folder, fileName) && (copy.Record!.Sending is not null || copy.HasEdits())))
         {
            return true;
         }

         IReadOnlyList<string> names = Folders.List(folder);
         return FolderWriter.Find(names, fileName) is not null
            || Writer.FindCompletePart(folder, names, fileName) is not null;
      }

      private void _checkFolder(string folder)
      {
         IReadOnlyList<string> names = Folders.List(folder);
         string first = Writer.FreeName(names, now => FolderNames.Part(CHECK_NAME, now));
         string second = Writer.FreeName(names, now => Path.ChangeExtension(FolderNames.Previous(CHECK_NAME, now), Path.GetExtension(first)));
         byte[] content = RandomNumberGenerator.GetBytes(32);
         List<string> left = [];
         bool isChecked = false;
         try
         {
            _createForCheck(folder, first, content, left);
            if (Writer.TryRename(folder, first, second))
            {
               left[0] = second;
               Folders.Sync(folder, second);
               isChecked = Folders.List(folder).Count(x => FolderNames.AreSame(x, first) || FolderNames.AreSame(x, second)) == 1
                  && _keepsWhatHasTheName(folder, first, second, content, left);
            }
         }
         finally
         {
            foreach (string name in left)
            {
               isChecked &= Writer.TryDelete(folder, name);
            }
         }

         if (!isChecked)
         {
            throw new VaultFolderException(VaultFolderIssue.Failed);
         }
      }

      // A save relies on it: another device can give the vault a new file between the two renames.
      private bool _keepsWhatHasTheName(string folder, string free, string taken, byte[] content, List<string> left)
      {
         _createForCheck(folder, free, RandomNumberGenerator.GetBytes(content.Length), left);
         bool isRefused;
         try
         {
            isRefused = !Writer.TryRename(folder, free, taken);
         }
         catch (VaultFolderException)
         {
            isRefused = true;
         }

         return isRefused
            && Folders.Read(folder, taken, FolderWriter.MaxVaultBytes) is { } kept
            && kept.AsSpan().SequenceEqual(content);
      }

      // Noted first: a creation that fails can leave its file.
      private void _createForCheck(string folder, string name, byte[] content, List<string> left)
      {
         left.Add(name);
         if (!Writer.TryCreate(folder, name, content))
         {
            _ = left.Remove(name);
            throw new VaultFolderException(VaultFolderIssue.Failed);
         }
      }

      private bool _add(string folder, string fileName, byte[] vault)
      {
         ArgumentNullException.ThrowIfNull(vault);

         if (vault.Length > FolderWriter.MaxVaultBytes || VaultFingerprint.TryRead(vault) is null)
         {
            throw new CorruptedSourceException("The file to add is not a complete vault.");
         }

         if (!FolderNames.IsUsable(fileName))
         {
            throw new ArgumentException("No vault can have this name.", nameof(fileName));
         }

         IReadOnlyList<string> names = Folders.List(folder);
         if (FolderWriter.Find(names, fileName) is not null)
         {
            return false;
         }

         string part = Writer.FreeName(names, now => FolderNames.Part(fileName, now));
         bool isOurs = true;
         bool isAdded = false;
         try
         {
            isOurs = Writer.TryCreate(folder, part, vault);
            isAdded = isOurs && Writer.TryRename(folder, part, fileName);
         }
         finally
         {
            if (isOurs && !isAdded)
            {
               _ = Writer.TryDelete(folder, part);
            }
         }

         if (!isOurs)
         {
            throw new VaultFolderException(VaultFolderIssue.Failed);
         }

         if (isAdded)
         {
            Writer.TrySync(folder, fileName);
         }

         return isAdded;
      }

      private UnsentReport _getUnsent(bool send)
      {
         _giveBackUnusedGrants();

         List<UnsentVault> left = [];
         List<string> news = [];
         foreach (WorkingCopy copy in GetClosedCopies())
         {
            if (send && _trySend(copy) is { Length: > 0 } text)
            {
               news.Add(text);
            }

            if (_failures.TryGetValue(copy.Id, out Exception? failure))
            {
               left.Add(new UnsentVault(copy.Id, NameText.Show(copy.Record?.FolderName ?? "?"), ErrorText.Describe(failure)));
            }
         }

         return new UnsentReport(left, news);
      }

      private string _trySend(WorkingCopy copy)
      {
         try
         {
            if (copy.Record is not null)
            {
               return _sendAndTell(copy).News;
            }

            // Its folder is unknown: the user picks one. Without a vault, nothing is lost.
            if (copy.HasEdits())
            {
               _failures[copy.Id] = new InvalidDataException("The record of a working copy cannot be read.");
               return string.Empty;
            }

            bool isDamaged = copy.IsDamaged();
            copy.Drop();
            return isDamaged ? WriteBackText.Describe(VaultWriteBackResult.WorkingCopyDamaged) : string.Empty;
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
         {
            // A file of the folder can be too big for a phone: the other vaults are sent all the same.
            AppServices.Log.Warn($"A vault could not be sent to its folder: {ErrorText.ForLog(ex)}");
            _remember(copy, ex);
         }

         return string.Empty;
      }

      private (VaultWriteBackResult Result, string News) _sendAndTell(WorkingCopy copy)
      {
         (VaultWriteBackResult result, string? conflict, string? other) = SendClosed(copy);
         if (result == VaultWriteBackResult.WorkingCopyDamaged)
         {
            copy.Drop();
         }

         return (result, WriteBackText.Join(WriteBackText.Describe(result, conflict), WriteBackText.DescribeOther(other)));
      }

      private MoveReport _moveUnsent(string id, string folder)
      {
         if (GetClosedCopies().FirstOrDefault(copy => copy.Id == id) is not { VaultPath.Length: > 0 } copy)
         {
            return new MoveReport(NewFolderName: null, string.Empty);
         }

         // The same folder is picked again when its access was lost: the record still tells what
         // it holds, and what was being written there.
         VaultRecord? former = copy.Record;
         bool isMoving = former?.Folder != folder;
         if (isMoving && copy.IsDamaged())
         {
            return new MoveReport(NewFolderName: null, _giveUp(copy));
         }

         string? newName = null;
         string other = string.Empty;
         if (isMoving)
         {
            // The new record does not name it: it is in the first folder.
            other = WriteBackText.DescribeOther(OtherLabelOf(copy), former?.FolderName);

            // Its last name, unless a conflict in the other folder gave it: that means nothing here.
            string localName = Path.GetFileName(copy.VaultPath);
            string fileName = former is not null && FolderNames.ConflictLabel(former.FileName) is null ? former.FileName : localName;
            string folderName = Folders.GetDisplayName(folder);
            copy.Save(new VaultRecord(folder, folderName, fileName, localName));
            newName = NameText.Show(folderName);
         }

         try
         {
            (VaultWriteBackResult result, string news) = _sendAndTell(copy);
            return newName is null || result == VaultWriteBackResult.WorkingCopyDamaged
               ? new MoveReport(NewFolderName: null, WriteBackText.Join(news, other))
               : new MoveReport(newName, WriteBackText.Join(Strings.Format(nameof(Strings.Login_VaultMoved), newName), news, other));
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
         {
            if (isMoving && former is not null)
            {
               // The first folder may be the one that answers next. A vault that already has its
               // name in the other one stays there: complete, and the next try finds it.
               if (copy.Record?.Sending is { } sending)
               {
                  _ = Writer.TryDelete(folder, sending.Part);
               }

               copy.Save(former);
            }
            else
            {
               _remember(copy, ex);
            }

            throw;
         }
      }

      // The storage damaged the copy since it was listed: there is nothing to put in another
      // folder. Its own folder may still have what was being written there. When it does not
      // answer, the user just turned away from it, and a complete part is found without the copy.
      private string _giveUp(WorkingCopy copy)
      {
         (_, string? conflict, _) = SendClosed(copy);
         copy.Drop();
         _ = _failures.Remove(copy.Id);
         return WriteBackText.Join(
            WriteBackText.Describe(VaultWriteBackResult.WorkingCopyDamaged, conflict),
            WriteBackText.DescribeOther(OtherLabelOf(copy), copy.Record?.FolderName));
      }

      // A copy whose only news is a longer activity log is tried again at the next start,
      // without a word: the user has nothing to lose.
      private void _remember(WorkingCopy copy, Exception failure)
      {
         bool hasEdits = true;
         try
         {
            hasEdits = copy.HasEdits();
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"A working copy could not be read: {ErrorText.ForLog(ex)}");
         }

         if (hasEdits)
         {
            _failures[copy.Id] = failure;
         }
         else
         {
            _ = _failures.Remove(copy.Id);
         }
      }

      // Once per run, before the user can pick a folder: a folder just picked, and not yet
      // saved in the settings, must not lose its access.
      private void _giveBackUnusedGrants()
      {
         if (_areUnusedGrantsGivenBack)
         {
            return;
         }

         _areUnusedGrantsGivenBack = true;

         // No folder in the settings: none was picked yet, or the settings could not be read.
         // Giving everything back would then take the user's own folder away.
         if (AppServices.DefaultVaultDirectory is not { } folder)
         {
            return;
         }

         HashSet<string> used = new(StringComparer.Ordinal) { folder };
         used.UnionWith(WorkingCopy.Enumerate(_workingDirectory).Select(static copy => copy.Record?.Folder).OfType<string>());

         try
         {
            Folders.KeepOnly(used);
         }
         catch (VaultFolderException ex)
         {
            AppServices.Log.Warn($"The access to unused folders could not be given back: {ErrorText.ForLog(ex)}");
         }
      }
   }

   /// <summary>A vault whose last changes are only on this device.</summary>
   /// <param name="Id">For <see cref="FolderVaults.MoveUnsentAsync"/>.</param>
   /// <param name="FolderName">Folder that lacks them, as it can be shown; <c>?</c> when unknown.</param>
   /// <param name="Reason">Localized, fit for the middle of a sentence.</param>
   internal sealed record UnsentVault(string Id, string FolderName, string Reason)
   {
      /// <summary>What to tell the user, localized.</summary>
      public string Text => Strings.Format(nameof(Strings.Login_Unsent), FolderName, Reason);
   }

   /// <summary>What became of the vaults that a session could not send to their folder.</summary>
   /// <param name="Left">What is still not in its folder.</param>
   /// <param name="News">Localized messages about what was sent: a vault put back, a conflict copy.</param>
   internal sealed record UnsentReport(IReadOnlyList<UnsentVault> Left, IReadOnlyList<string> News);

   /// <summary>What became of a vault that the user wanted in another folder.</summary>
   /// <param name="NewFolderName">Name of the folder that has it now, as it can be shown; <c>null</c> when it did not move.</param>
   /// <param name="News">Localized message for the user; empty when there is nothing to say.</param>
   internal sealed record MoveReport(string? NewFolderName, string News);
}
