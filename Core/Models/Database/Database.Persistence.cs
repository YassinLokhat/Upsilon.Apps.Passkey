using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   public sealed partial class Database
   {
      private int _closed;

      // Completed once the first close has torn the vault down.
      private readonly TaskCompletionSource _tornDown = new(TaskCreationOptions.RunContinuationsAsynchronously);

      // Held by a whole save, by a deletion, and by the last writes and the
      // teardown of a close, so that none of them meets another halfway: a close
      // waits for a save already running, and a save that comes after a close
      // finds no user. Taken before any other lock of the vault, the session
      // timer's included. Host code (events) never runs under it.
      private readonly Lock _sessionGate = new();

      // Written under _sessionGate, once the vault is created. The first one is the
      // user the host gets: nobody until a login has checked the log and read the
      // unsaved changes, so that nothing is edited, saved or sealed before. The
      // login itself works on User, set as soon as the passkeys unlock the vault.
      private User? _loggedInUser;
      private bool _isTornDown;
      private bool _isDeleted;

      // 1 while a login runs: another one is refused.
      private int _isLoggingIn;

      private void _save(bool logSaveEvent, bool refreshAlerts = true, AutoSaveMergeBehavior? merged = null)
      {
         lock (_sessionGate)
         {
            _saveActivities(rebuildStringActivities: true);
            _saveDatabase(logSaveEvent, refreshAlerts, merged);
         }

         DatabaseSaved?.Invoke(this, EventArgs.Empty);
      }

      private void _saveDatabase(bool logSaveEvent, bool refreshAlerts, AutoSaveMergeBehavior? merged)
      {
         User user = User ?? throw new NullValueException(nameof(User));
         Username = user.Username;

         // Anchor the activity log's seal inside the (tamper-proof) database so a
         // later rollback or signature strip of the log becomes detectable. The
         // activities were just sealed by the _saveActivities call above (and
         // re-encrypted when retention pruning dropped entries or NeedsReview
         // flags were edited).
         user.ActivitySealWatermark = ActivityCenter.GetSealedCount();

         // Re-stretching every passkey on each Save is the most expensive step of
         // a save (PBKDF2 × N). Skip it when neither the username nor the master
         // passkeys changed; the session already holds the derived key material.
         // New keys are only derived here: the session switches to them once the
         // file is sealed with them.
         int credentialVersion = user.CredentialVersion;
         string[] passkeys = user.CredentialChanged
            ? [CryptographyCenter.GetHash(user.Username), .. user.Passkeys.Select(x => CryptographyCenter.GetSlowHash(x.Reveal(), _slowHashParameters))]
            : Passkeys;

         // One atomic replace writes the header (the file's stretching
         // parameters, so the database can always be reopened with the exact
         // parameters it was encrypted with) and the database, and removes the
         // autosave entry. After a crash the file holds either the previous
         // database with its autosave, or this one without any: never a database
         // next to an autosave sealed with other passkeys, which no login could
         // read. The autosave is held meanwhile, so no deferred flush writes its
         // entry again, and a failed commit changes nothing in the session
         // either: same keys, same pending changes.
         AutoSave.CommitAndClear(() =>
         {
            // A credential change stored since the keys were derived, or being
            // stored now, would leave the vault sealed with keys of credentials
            // the user written below no longer holds.
            if (user.CredentialVersion != credentialVersion
               || user.CredentialWriteInProgress)
            {
               throw new InvalidOperationException("The username or the passkeys changed while the vault was being saved.");
            }

            FileLocker.Commit([
               new(HeaderFileEntry, _slowHashParameters.SerializeWith(SerializationCenter), []),
               new(DatabaseFileEntry, user.SerializeWith(SerializationCenter), passkeys),
               new(AutoSaveFileEntry, null, []),
            ]);

            Passkeys = passkeys;

            // The file now holds the credentials of credentialVersion. A
            // change made during the commit is newer: it stays pending.
            user.MarkCredentialSaved(credentialVersion);

            // An edit made from here on is undone back to the saved value.
            EditHistory.EndStep();
         });

         if (logSaveEvent)
         {
            ActivityCenter.AddActivity(itemId: string.Empty,
               Username,
               serviceName: null,
               accountName: null,
               fieldName: null,
               fieldValue: null,
               parentName: null,
               eventType: ActivityEventType.DatabaseSaved,
               needsReview: false);
         }

         if (merged is { } mergeBehavior)
         {
            _logMerge(mergeBehavior);
         }

         _flushActivitiesOnceSaved();

         if (refreshAlerts)
         {
            _queueAlertScan();
         }

         user.ResetTimer();
      }

      // DatabaseSaved (and any earlier debounced item events) should hit disk
      // before Save returns. When the disk refuses them, the save is done all the
      // same: the vault is written, its changes are no longer pending, and a host
      // told otherwise would put back values, passkeys included, that the file no
      // longer holds. The entries stay pending (see ActivityCenter.Save). A file
      // that another program has just put in place of ours, or whose archive no
      // longer opens, is reported: what this save wrote can no longer be read.
      private void _flushActivitiesOnceSaved()
      {
         try
         {
            ActivityCenter.Flush();
         }
         catch (Exception ex) when (ex is (IOException or UnauthorizedAccessException)
            and not ExternalVaultReplacedException)
         {
            System.Diagnostics.Trace.TraceWarning($"The activity log could not be written after a save: {ex.GetType().Name}");
         }
      }

      private void _saveActivities(bool rebuildStringActivities)
      {
         if (User is null)
         {
            throw new NullValueException(nameof(User));
         }

         ActivityCenter.Save(rebuildStringActivities);
      }

      internal void Close(bool logCloseEvent, bool loginTimeoutReached)
      {
         // Hosts may close from several paths (logout, idle timeout, Delete):
         // only the first one flushes, tears down and raises DatabaseClosed. The
         // others wait for it: a host may exit as soon as its call returns, which
         // would cut short what an auto-logout is still writing.
         if (Interlocked.Exchange(ref _closed, 1) != 0)
         {
            // Unless this thread is the one they would wait for: the one that
            // closes, or that saves while the close waits for it.
            if (!_sessionGate.IsHeldByCurrentThread)
            {
               _tornDown.Task.Wait();
            }

            return;
         }

         // A failed flush (I/O error, external replace) must still release the
         // file handle and the sibling .lock, otherwise the vault stays locked
         // until the process exits.
         Exception? failure = null;
         try
         {
            lock (_sessionGate)
            {
               try
               {
                  _flushOnClose(logCloseEvent);
               }
               finally
               {
                  _teardownSession();
               }
            }
         }
         catch (Exception ex)
         {
            // For the event: after an auto-logout, nobody else gets it.
            failure = ex;
            throw;
         }
         finally
         {
            // Before the events: a handler may close the vault again.
            _tornDown.SetResult();
            _notifyClosed(loginTimeoutReached, failure);
         }
      }

      private void _flushOnClose(bool logCloseEvent)
      {
         if (_loggedInUser is null)
         {
            // A login may be running on another thread: the file keeps its unsaved
            // changes, and its log is not sealed.
            _logOut_NoLock();
         }

         // An auto-logout can close the vault while it is being deleted: no file is left
         // for its log.
         if (logCloseEvent && !_isDeleted)
         {
            if (User is not null)
            {
               bool needsReview = AutoSave.Any();

               if (needsReview)
               {
                  // Debounced edits may not have reached the ZIP yet; flush so
                  // the recovery file is present for the next Open.
                  AutoSave.Flush();
               }
               else
               {
                  AutoSave.Clear(deleteFile: true);
               }

               ActivityCenter.AddActivity(itemId: string.Empty,
                  Username,
                  serviceName: null,
                  accountName: null,
                  fieldName: nameof(needsReview),
                  fieldValue: needsReview ? "1" : string.Empty,
                  parentName: null,
                  eventType: ActivityEventType.UserLoggedOut,
                  needsReview);
            }

            ActivityCenter.AddActivity(itemId: string.Empty,
               Username,
               serviceName: null,
               accountName: null,
               fieldName: null,
               fieldValue: null,
               parentName: null,
               eventType: ActivityEventType.DatabaseClosed,
               needsReview: false);

            if (_loggedInUser is null)
            {
               _ = _writeIfRoom(ActivityCenter.Flush);
            }
            else
            {
               // Seal + write while the private key is still available. Must run
               // before User is cleared below.
               ActivityCenter.Flush();
            }
         }
         else
         {
            AutoSave.Clear(deleteFile: false);
            ActivityCenter.CancelPending();
         }
      }

      private void _teardownSession()
      {
         _isTornDown = true;

         // Stop the session timer before tearing down the file handle: this waits
         // for a tick that is recording the timeout, and the later ones do
         // nothing, so that none of them meets the disposed FileLocker.
         User?.StopTimer();

         // First: each waits for a deferred write already running, which still
         // needs the keys and the file released below.
         AutoSave.Dispose();
         ActivityCenter.EndDeferredWrites();

         _logOut_NoLock();
         Username = string.Empty;
         Passkeys = [];

         // An alert holds the accounts it is about: a scan still running must not
         // publish any from here on.
         lock (_alertScanGate)
         {
            _ = Interlocked.Increment(ref _alertScanGeneration);
            _coreAlerts.Clear();
         }

         // Waits for any other write of the log already running, which still needs
         // the file released below.
         ActivityCenter.Dispose();

         FileLocker.Dispose();
      }

      private void _beginSession(User user)
      {
         lock (_sessionGate)
         {
            ObjectDisposedException.ThrowIf(_isTornDown, this);

            User = user;
         }
      }

      private void _endLogin(bool hasSucceeded)
      {
         lock (_sessionGate)
         {
            if (_isTornDown)
            {
               // A close does not wait for a login running on another thread: drop
               // what this one left in the closed vault.
               _teardownSession();
            }
            else if (hasSucceeded)
            {
               _loggedInUser = User;
            }
            else if (_loggedInUser is null)
            {
               // The unsaved changes may not have been read, nor the log checked:
               // leave the session logged out, so that nothing is saved over the
               // changes, and that Close neither records a logout nor seals the log.
               _logOut_NoLock();
            }
         }
      }

      // Only a logged-in user can make room in a full vault, by shortening its log:
      // a login, or a close without one, goes on when that is why a write is
      // refused. Merged changes stay unsaved, and entries of the log pending.
      private static bool _writeIfRoom(Action write)
      {
         try
         {
            write();
            return true;
         }
         catch (VaultFullException ex)
         {
            System.Diagnostics.Trace.TraceWarning($"The vault took no more data: {ex.Message}");
            return false;
         }
      }

      // Caller must hold _sessionGate.
      private void _logOut_NoLock()
      {
         User?.StopTimer();
         User = null;
         _loggedInUser = null;
      }

      // Runs host code, possibly on the session timer thread (auto-logout), once
      // the vault is torn down: a throwing HistoryChanged subscriber cannot leave
      // the user decrypted, nor keep DatabaseClosed from the host.
      private void _notifyClosed(bool loginTimeoutReached, Exception? failure)
      {
         try
         {
            // Drop undo/redo secret-bearing JSON with the session (never persisted).
            EditHistory.Close();
         }
         finally
         {
            DatabaseClosed?.Invoke(this, new(loginTimeoutReached, failure));
         }
      }

      private void _handleAutoSave(AutoSaveMergeBehavior mergeAutoSave)
      {
         if (User is null)
         {
            throw new NullValueException(nameof(User));
         }

         if (!FileLocker.Exists(AutoSaveFileEntry))
         {
            return;
         }

         switch (mergeAutoSave)
         {
            case AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile:
               // The save below removes the autosave in the replace that writes
               // the merged database: until that replace succeeds, a crash or a
               // failed save leaves the changes in the file.
               AutoSave.ApplyChanges(deleteFile: false);
               // Merged changes can rebuild services and accounts wholesale.
               User.NormalizeSettings();
               // Apply may rename the user; sync before logging so the merge
               // activity carries the post-merge username. _save logs it once the
               // vault is written, sealed with that save and visible to Login's
               // alert scan (skip mid-login refresh below): in a full vault, the
               // changes stay unsaved, and the log says so.
               Username = User.Username;
               if (!_writeIfRoom(() => _save(logSaveEvent: false, refreshAlerts: false, mergeAutoSave)))
               {
                  _logMerge(AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
               }

               break;
            case AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile:
               AutoSave.ApplyChanges(deleteFile: false);
               User.NormalizeSettings();
               Username = User.Username;
               _logMerge(mergeAutoSave);
               _ = _writeIfRoom(() => _saveActivities(rebuildStringActivities: false));
               break;
            case AutoSaveMergeBehavior.DontMergeAndRemoveAutoSaveFile:
               AutoSave.Clear(deleteFile: true);
               _logMerge(mergeAutoSave);
               break;
            case AutoSaveMergeBehavior.DontMergeAndKeepAutoSaveFile:
            default:
               _logMerge(mergeAutoSave);
               break;
         }
      }

      private void _logMerge(AutoSaveMergeBehavior mergeBehavior)
         => ActivityCenter.AddActivity(itemId: string.Empty,
            Username,
            serviceName: null,
            accountName: null,
            fieldName: null,
            fieldValue: null,
            parentName: null,
            eventType: _toActivityEventType(mergeBehavior),
            needsReview: true);

      // Maps an auto-save handling outcome to the activity event that records it.
      // The two enums are deliberately independent: this explicit switch replaces
      // a brittle numeric cast that relied on their values coinciding, so
      // reordering either enum can no longer silently log the wrong event. A new
      // AutoSaveMergeBehavior value now forces a compile-time review here.
      private static ActivityEventType _toActivityEventType(AutoSaveMergeBehavior mergeBehavior) => mergeBehavior switch
      {
         AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile => ActivityEventType.MergeAndSaveThenRemoveAutoSaveFile,
         AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile => ActivityEventType.MergeWithoutSavingAndKeepAutoSaveFile,
         AutoSaveMergeBehavior.DontMergeAndRemoveAutoSaveFile => ActivityEventType.DontMergeAndRemoveAutoSaveFile,
         AutoSaveMergeBehavior.DontMergeAndKeepAutoSaveFile => ActivityEventType.DontMergeAndKeepAutoSaveFile,
         _ => ActivityEventType.None,
      };
   }
}
