using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   internal sealed class SessionService : ISessionService, IDisposable
   {
      private readonly Lock _gate = new();
      private readonly Dictionary<IDatabase, TrackedVault> _tracked = new(ReferenceEqualityComparer.Instance);
      private Task _lastTurn = Task.CompletedTask;
      private IDatabase? _database;
      private IClipboardService? _clipboard;
      private bool _disposed;

      /// <summary>Creates the session service and its alert broker.</summary>
      public SessionService()
      {
         Alerts = new AlertBroker(_evaluateHostPosture);
      }

      public IDatabase? Database
      {
         get
         {
            lock (_gate)
            {
               return _database;
            }
         }
      }

      public IUser? User => Database?.User;

      public AlertBroker Alerts { get; }

      public event EventHandler? SessionChanged;

      public event EventHandler<VaultWriteBackEventArgs>? WriteBackCompleted;

      public string SourceProblem
      {
         get
         {
            Func<string>? problem;
            lock (_gate)
            {
               problem = _database is not null && _tracked.TryGetValue(_database, out TrackedVault? tracked)
                  ? tracked.Problem
                  : null;
            }

            return problem?.Invoke() ?? string.Empty;
         }
      }

      public void TrackVaultSource(IDatabase database, IVaultSource source)
      {
         ArgumentNullException.ThrowIfNull(database);
         ArgumentNullException.ThrowIfNull(source);

         lock (_gate)
         {
            _tracked[database] = new TrackedVault(source);
         }

         // Core raises DatabaseClosed after the final flush and once the file
         // lock is released, so the working copy is complete at that point.
         database.DatabaseClosed += _onDatabaseClosed;
         if (source.IsWorkingCopy)
         {
            // Not only the session's vault: the login saves too, before the session starts.
            database.DatabaseSaved += _onDatabaseSaved;
         }
      }

      public Task<VaultWriteBackResult?> FlushToSourceAsync()
         => Database is { } database
            ? _flushAsync(database)
            : Task.FromResult<VaultWriteBackResult?>(null);

      public Task<VaultDeleteResult> DeleteVaultAsync(IDatabase database)
      {
         ArgumentNullException.ThrowIfNull(database);

         bool isOpen;
         VaultDeletion deletion = new();
         TrackedVault? tracked = null;
         lock (_gate)
         {
            isOpen = ReferenceEquals(_database, database);
            if (isOpen && _tracked.TryGetValue(database, out tracked))
            {
               tracked.Deletion = deletion;
            }
         }

         // An auto-logout came first, and another vault may be open since. Core may be the only
         // one to know yet: see below.
         if (!isOpen)
         {
            return Task.FromResult(VaultDeleteResult.SessionEnded);
         }

         bool isDeleted = false;
         try
         {
            database.Delete();
            isDeleted = true;
         }
         catch (NullValueException)
         {
            // The vault is closed, and its session ends as usual.
            return Task.FromResult(VaultDeleteResult.SessionEnded);
         }
         finally
         {
            if (!isDeleted)
            {
               lock (_gate)
               {
                  tracked?.Deletion = null;
               }
            }

            deletion.SetDeletedByCore(isDeleted);
         }

         EndSession(closeDatabase: false);

         if (tracked is null)
         {
            // Untracked vaults are the real file: Core's delete is the whole job.
            deletion.SetResult(VaultDeleteResult.Deleted);
         }

         return deletion.Result;
      }

      public async Task SaveThenRenameAtEndAsync(IDatabase database, VaultRename rename)
      {
         ArgumentNullException.ThrowIfNull(database);
         ArgumentNullException.ThrowIfNull(rename);

         TrackedVault? tracked;
         lock (_gate)
         {
            // Before the save, which an auto-logout can follow at once.
            if (_tracked.TryGetValue(database, out tracked))
            {
               tracked.Rename = rename;
            }
         }

         bool isSaved = false;
         try
         {
            await database.SaveAsync().ConfigureAwait(false);
            isSaved = true;
         }
         finally
         {
            rename.SetSaved(isSaved);
         }

         if (tracked is null)
         {
            // Nothing says where the vault comes from: it keeps its name.
            rename.SetOutcome(new VaultRenameOutcome(false, VaultWriteBackResult.Skipped, NameText.Show(database.DatabaseFile)));
         }
      }

      public void StartSession(IDatabase database)
      {
         ArgumentNullException.ThrowIfNull(database);

         // With none open, nothing to end: a copy made before the login keeps its delay.
         if (Database is not null)
         {
            EndSession();
         }

         lock (_gate)
         {
            _database = database;
         }

         _attachClipboard();
         Alerts.Attach(database);

         AppServices.Log.Info("Session started.");
         UiThread.Post(() =>
         {
            _applySessionLanguage();
            _applySessionAppearance();
            SessionChanged?.Invoke(this, EventArgs.Empty);
         });
      }

      public void EndSession(bool closeDatabase = true)
      {
         IDatabase? database;
         lock (_gate)
         {
            database = _database;
            _database = null;
         }

         if (database is null)
         {
            Teardown.RunAll(_detachClipboard, _clearClipboard);
            return;
         }

         // Whatever fails, the clipboard or the alerts, the vault closes.
         Teardown.RunAll(
            _detachClipboard,
            _clearClipboard,
            Alerts.Detach,
            () =>
            {
               if (closeDatabase)
               {
                  _close(database);
               }
            },
            _announceEnd);
      }

      public async Task<bool> FlushWriteBacksAsync(TimeSpan timeout)
      {
         Task lastTurn;
         lock (_gate)
         {
            lastTurn = _lastTurn;
         }

         try
         {
            await lastTurn.WaitAsync(timeout).ConfigureAwait(false);
            return true;
         }
         catch (TimeoutException)
         {
            AppServices.Log.Warn("Vault write-back still pending after the flush timeout.");
            return false;
         }
      }

      public async Task<T> RunSourceOperationAsync<T>(Func<Task<T>> operation)
      {
         ArgumentNullException.ThrowIfNull(operation);

         T result = default!;
         await _enqueue(async () => result = await operation().ConfigureAwait(false)).ConfigureAwait(false);
         return result;
      }

      public void ApplySessionLanguage()
         => _applySessionLanguage();

      public void ApplySessionAppearance(bool forceRefresh = false)
         => _applySessionAppearance(forceRefresh);

      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;
         EndSession();
         Alerts.Dispose();
         SessionChanged = null;
         WriteBackCompleted = null;
      }

      private void _applySessionLanguage()
         => _ = LocalizationService.Apply(User?.Settings.Language);

      private void _applySessionAppearance(bool forceRefresh = false)
         => AppServices.Theme?.Apply(
            ThemePreferences.GetCodeOrDefault(User?.Settings.Theme),
            AccentPreferences.GetCodeOrDefault(User?.Settings.Accent),
            forceRefresh);

      private void _announceEnd()
      {
         AppServices.Log.Info("Session ended.");
         UiThread.Post(() =>
         {
            // Back to the login screen's look: Windows' language (English when
            // it is not shipped) and theme, with the default accent.
            _ = LocalizationService.Apply(LocalizationService.SystemCode);
            AppServices.Theme?.Apply(ThemePreferences.SystemCode, AccentPreferences.DefaultCode);
            SessionChanged?.Invoke(this, EventArgs.Empty);
         });
      }

      private static void _clearClipboard() => AppServices.Clipboard?.ClearIfStillOwned();

      private void _attachClipboard()
      {
         IClipboardService? clipboard = AppServices.Clipboard;
         lock (_gate)
         {
            if (ReferenceEquals(_clipboard, clipboard))
            {
               return;
            }

            if (_clipboard is not null)
            {
               _clipboard.SecretCopied -= _onSecretCopied;
            }

            _clipboard = clipboard;
            if (clipboard is not null)
            {
               clipboard.SecretCopied += _onSecretCopied;
            }
         }
      }

      private void _detachClipboard()
      {
         lock (_gate)
         {
            if (_clipboard is not null)
            {
               _clipboard.SecretCopied -= _onSecretCopied;
               _clipboard = null;
            }
         }
      }

      private void _onSecretCopied(object? sender, ClipboardSecretCopiedEventArgs e)
         => User?.RememberClipboardSecret(e.Text);

      private void _close(IDatabase database)
      {
         try
         {
            database.CloseQuietly();
         }
         finally
         {
            _releaseSource(database);
         }
      }

      private void _onDatabaseSaved(object? sender, EventArgs e)
      {
         if (sender is IDatabase database)
         {
            _ = _flushAsync(database);
         }
      }

      private void _onDatabaseClosed(object? sender, LogoutEventArgs e)
      {
         if (sender is IDatabase database)
         {
            _releaseSource(database);
         }
      }

      /// <summary>
      /// Queues the last operation on the source of a vault that closed. Not only for
      /// <see cref="IDatabase.DatabaseClosed"/>: when another thread is already closing the
      /// vault, <see cref="IDatabase.Close"/> can return before that event, and whoever then
      /// waits for the queue must find this operation in it.
      /// </summary>
      private void _releaseSource(IDatabase database)
      {
         TrackedVault? tracked;
         VaultDeletion? deletion;
         VaultRename? rename;
         Turn turn;
         lock (_gate)
         {
            if (!_tracked.Remove(database, out tracked))
            {
               return;
            }

            deletion = tracked.Deletion;
            rename = tracked.Rename;
            turn = _takeTurn_NoLock();
         }

         database.DatabaseClosed -= _onDatabaseClosed;
         database.DatabaseSaved -= _onDatabaseSaved;
         _ = turn.RunAsync(() => _endAsync(tracked.Source, deletion, rename));
      }

      // An auto-logout can close the vault right before Core deletes it: this session then ends
      // like any other. ExecuteSynchronously, as an await would leave the UI thread here: a host
      // with paths goes on inline.
      private Task _endAsync(IVaultSource source, VaultDeletion? deletion, VaultRename? rename)
         => deletion is null
            ? _writeBackThenDisposeAsync(source, rename)
            : deletion.CoreIsOver.ContinueWith(
               _ => deletion.IsDeletedByCore ? _deleteThenDisposeAsync(source, deletion) : _writeBackThenDisposeAsync(source, rename),
               CancellationToken.None,
               TaskContinuationOptions.ExecuteSynchronously,
               TaskScheduler.Default).Unwrap();

      /// <summary>
      /// One source operation at a time, in request order: a new session or a
      /// flush must not race a previous write on the same durable source.
      /// </summary>
      private Task _enqueue(Func<Task> work)
      {
         Turn turn;
         lock (_gate)
         {
            turn = _takeTurn_NoLock();
         }

         return turn.RunAsync(work);
      }

      // Caller must hold _gate, and run the turn once out of it: the next ones wait for it.
      private Turn _takeTurn_NoLock()
      {
         Turn turn = new(_lastTurn);
         _lastTurn = turn.Over;
         return turn;
      }

      private async Task<VaultWriteBackResult?> _flushAsync(IDatabase database)
      {
         VaultWriteBackResult? result = null;
         await _enqueue(async () => result = await _flushInTurnAsync(database).ConfigureAwait(false)).ConfigureAwait(false);
         return result;
      }

      private async Task<VaultWriteBackResult?> _flushInTurnAsync(IDatabase database)
      {
         // Closed or deleted since: that has its own turn, with the last state.
         if (_getOpenSource(database) is not { } source)
         {
            return null;
         }

         VaultWriteBackResult result = VaultWriteBackResult.Failed;
         Exception? localFailure = null;
         try
         {
            // It writes to the disk, and waits for a write already running: never on the UI thread.
            await Task.Run(database.FlushPendingChanges).ConfigureAwait(false);
         }
         catch (Exception ex) when (_isSourceFailure(ex))
         {
            // Writing back the older file would claim the latest edits are saved.
            AppServices.Log.Warn($"Flushing pending changes failed: {ErrorText.ForLog(ex)}");
            localFailure = ex;
         }

         Exception? failure = localFailure;
         if (failure is null)
         {
            (result, failure) = await _tryWriteBackAsync(source).ConfigureAwait(false);
         }

         string? conflict = source.ConflictLabel;
         string describe() => localFailure is null
            ? WriteBackText.Describe(result, conflict, failure)
            : Strings.Format(nameof(Strings.Login_LocalSaveFailed), SaveFailureText.DescribeReason(localFailure));

         // Closed or deleted while it ran, which may be why it failed.
         if (!_tryNoteProblem(database, failure is null ? null : describe) && failure is not null)
         {
            return null;
         }

         _report(source, VaultWriteBackStage.Open, result, describe());
         return result;
      }

      /// <returns><c>false</c> when the vault is no longer open.</returns>
      private bool _tryNoteProblem(IDatabase database, Func<string>? problem)
      {
         lock (_gate)
         {
            if (!_tracked.TryGetValue(database, out TrackedVault? tracked) || tracked.Deletion is not null)
            {
               return false;
            }

            tracked.Problem = problem;
            return true;
         }
      }

      private IVaultSource? _getOpenSource(IDatabase database)
      {
         lock (_gate)
         {
            return _tracked.TryGetValue(database, out TrackedVault? tracked) && tracked.Deletion is null
               ? tracked.Source
               : null;
         }
      }

      private async Task _writeBackThenDisposeAsync(IVaultSource source, VaultRename? rename)
      {
         VaultWriteBackResult result = VaultWriteBackResult.Failed;
         Exception? failure = null;
         bool renamed = false;
         try
         {
            (result, failure) = await _tryWriteBackAsync(source).ConfigureAwait(false);
            if (rename is not null
               && result is VaultWriteBackResult.Written or VaultWriteBackResult.Skipped or VaultWriteBackResult.Restored
               && await rename.Saved.ConfigureAwait(false))
            {
               renamed = await _tryRenameAsync(source, rename.NewFileName).ConfigureAwait(false);
               if (!renamed)
               {
                  // Maybe because someone replaced or removed the vault since that write. The
                  // working copy goes next, so its changes are looked after once more.
                  (VaultWriteBackResult last, Exception? reason) = await _tryWriteBackAsync(source).ConfigureAwait(false);
                  if (last is not (VaultWriteBackResult.Written or VaultWriteBackResult.Skipped))
                  {
                     (result, failure) = (last, reason);
                  }
               }
            }
         }
         finally
         {
            // Even after a failure that nobody foresaw: the vault can be opened again, and
            // whoever waits for its new name gets an answer.
            string location = source.Location;
            await _disposeAsync(source).ConfigureAwait(false);
            _report(source, VaultWriteBackStage.Last, result, WriteBackText.Describe(result, source.ConflictLabel, failure));
            rename?.SetOutcome(new VaultRenameOutcome(renamed, result, location));
         }
      }

      private static async Task<bool> _tryRenameAsync(IVaultSource source, string newFileName)
      {
         try
         {
            return await source.RenameAsync(newFileName).ConfigureAwait(false);
         }
         catch (Exception ex) when (_isSourceFailure(ex))
         {
            AppServices.Log.Error($"Vault rename failed: {ErrorText.ForLog(ex)}");
            return false;
         }
      }

      private async Task _deleteThenDisposeAsync(IVaultSource source, VaultDeletion deletion)
      {
         VaultDeleteResult result = VaultDeleteResult.Failed;
         try
         {
            result = await source.DeleteAsync().ConfigureAwait(false)
               ? VaultDeleteResult.Deleted
               : VaultDeleteResult.ChangedElsewhere;
         }
         catch (Exception ex) when (_isSourceFailure(ex))
         {
            AppServices.Log.Error($"Vault delete failed: {ErrorText.ForLog(ex)}");

            // At a path, Core's delete was that of the vault itself.
            result = source.IsWorkingCopy ? VaultDeleteResult.Failed : VaultDeleteResult.LeftoverKept;
         }
         finally
         {
            // As at the end of any session: whoever waits gets an answer.
            await _disposeAsync(source).ConfigureAwait(false);
            _report(
               source,
               VaultWriteBackStage.Deletion,
               result == VaultDeleteResult.Deleted ? VaultWriteBackResult.Skipped : VaultWriteBackResult.Failed,
               _describeDeletion(result, source.ConflictLabel));
            deletion.SetResult(result);
         }
      }

      private static string _describeDeletion(VaultDeleteResult result, string? conflictLabel) => result switch
      {
         VaultDeleteResult.Deleted => string.Empty,
         VaultDeleteResult.ChangedElsewhere when conflictLabel is not null => WriteBackText.Join(
            Strings.Login_VaultDeleteRefused,
            Strings.Format(nameof(Strings.Login_OpenVersionKept), conflictLabel)),
         VaultDeleteResult.ChangedElsewhere => Strings.Login_VaultDeleteRefused,
         VaultDeleteResult.LeftoverKept => Strings.Msg_VaultLeftoverKept,
         _ => Strings.Msg_VaultDeleteFailed,
      };

      private static async Task<(VaultWriteBackResult Result, Exception? Failure)> _tryWriteBackAsync(IVaultSource source)
      {
         try
         {
            return (await source.WriteBackAsync().ConfigureAwait(false), null);
         }
         catch (Exception ex) when (_isSourceFailure(ex))
         {
            AppServices.Log.Error($"Vault write-back failed: {ErrorText.ForLog(ex)}");
            return (VaultWriteBackResult.Failed, ex);
         }
      }

      private static async Task _disposeAsync(IVaultSource source)
      {
         try
         {
            await source.DisposeAsync().ConfigureAwait(false);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"Vault working copy cleanup failed: {ErrorText.ForLog(ex)}");
         }
      }

      // Those of the disk or the folder, then those of a vault that closes meanwhile
      // (ObjectDisposedException is an InvalidOperationException), is damaged, or is too big
      // for the memory of a phone.
      private static bool _isSourceFailure(Exception ex)
         => ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or NotSupportedException
            or InvalidDataException
            or CorruptedSourceException
            or OutOfMemoryException;

      private void _report(IVaultSource source, VaultWriteBackStage stage, VaultWriteBackResult result, string message)
      {
         if (!source.IsWorkingCopy
            && result is not (VaultWriteBackResult.Conflict or VaultWriteBackResult.Failed or VaultWriteBackResult.SourceDamaged))
         {
            return;
         }

         // The message of a failure is forgotten once a later write succeeds, and that one tells
         // the other version. So does the next opening, or the next start.
         string text = result == VaultWriteBackResult.Failed && stage != VaultWriteBackStage.Deletion
            ? message
            : WriteBackText.Join(message, WriteBackText.DescribeOther(source.TakeOtherLabel()));
         UiThread.Post(() => WriteBackCompleted?.Invoke(this, new VaultWriteBackEventArgs(result, text, stage)));
      }

      private HostSecurityIssue _evaluateHostPosture()
      {
         HostSecurityIssue issues = HostSecurityIssue.None;

         if ((AppServices.Settings?.Current.LoginIdleTimeoutSeconds ?? 1) <= 0)
         {
            issues |= HostSecurityIssue.IdleLoginDisabled;
         }

         // No alert while a build or an update runs: the filter is detached, or not
         // built yet.
         if (AppServices.Capabilities.SupportsOfflineLeakFilter
            && !AppServices.PasswordFactory.HasLocalFilter
            && !AppServices.OfflineLeakFilterUpdate.IsBusy)
         {
            issues |= HostSecurityIssue.OfflineLeakFilterUnavailable;
         }

         return issues;
      }

      /// <summary>
      /// An open vault and where it comes from. <see cref="_gate"/> guards what is asked of
      /// it for the end of its session, and how its last write ended.
      /// </summary>
      private sealed class TrackedVault(IVaultSource source)
      {
         public IVaultSource Source { get; } = source;

         /// <summary>Set while the vault is being deleted: nothing is written back any more.</summary>
         public VaultDeletion? Deletion { get; set; }

         public VaultRename? Rename { get; set; }

         /// <summary>
         /// Describes why its last write failed; <c>null</c> once one succeeded. Not a text: the
         /// language of the vault is applied after the login.
         /// </summary>
         public Func<string>? Problem { get; set; }
      }

      /// <summary>
      /// A deletion the user asked for: Core's file goes first, then the durable vault, in its
      /// turn. The vault closes before Core's own part is over, so that turn waits for it.
      /// </summary>
      private sealed class VaultDeletion
      {
         // Not RunContinuationsAsynchronously: the turn goes on inline.
         private readonly TaskCompletionSource _coreIsOver = new();
         private readonly TaskCompletionSource<VaultDeleteResult> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

         public Task CoreIsOver => _coreIsOver.Task;

         /// <summary>Known once <see cref="CoreIsOver"/> completed.</summary>
         public bool IsDeletedByCore { get; private set; }

         public Task<VaultDeleteResult> Result => _result.Task;

         public void SetDeletedByCore(bool isDeleted)
         {
            IsDeletedByCore = isDeleted;
            _coreIsOver.SetResult();
         }

         public void SetResult(VaultDeleteResult result) => _result.SetResult(result);
      }

      /// <summary>A place in the queue of source operations.</summary>
      private sealed class Turn(Task previous)
      {
         private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);

         /// <summary>
         /// Completes after the operation, and never fails: its failure is for whoever asked
         /// for it, not for those who wait for their turn.
         /// </summary>
         public Task Over => _over.Task;

         // At once, on the caller's thread, when nothing is running: a host with paths then
         // goes on inline. A source that can be slow leaves that thread by itself.
         public async Task RunAsync(Func<Task> work)
         {
            try
            {
               await previous.ConfigureAwait(false);
               await work().ConfigureAwait(false);
            }
            finally
            {
               _over.SetResult();
            }
         }
      }
   }
}
