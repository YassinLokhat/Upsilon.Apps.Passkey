using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   public sealed partial class Database
   {
      private int _closed;

      // Held by a whole save, by a deletion, and by the last writes and the
      // teardown of a close, so that none of them meets another halfway: a close
      // waits for a save already running, and a save that comes after a close
      // finds no user. Taken before the locks of AutoSave, ActivityCenter and
      // FileLocker. The session timer closes while holding its own lock, which a
      // teardown waits for: only the close that sets _closed first takes this
      // one, and a save never takes the timer's. Host code (events) never runs
      // under it.
      private readonly Lock _sessionGate = new();

      private void _save(bool logSaveEvent, bool refreshAlerts = true)
      {
         lock (_sessionGate)
         {
            _saveActivities(rebuildStringActivities: true);
            _saveDatabase(logSaveEvent, refreshAlerts);
         }

         DatabaseSaved?.Invoke(this, EventArgs.Empty);
      }

      private void _saveDatabase(bool logSaveEvent, bool refreshAlerts = true)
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

         _flushActivitiesOnceSaved();

         if (refreshAlerts)
         {
            _queueAlertScan();
         }

         user.ResetTimer();
      }

      // DatabaseSaved (and any earlier debounced item events) should hit disk
      // before Save returns. When they cannot, the save is done all the same: the
      // vault is written, its changes are no longer pending, and a host told
      // otherwise would put back values, passkeys included, that the file no
      // longer holds. The entries stay pending (see ActivityCenter.Save). A file
      // another program has just put in place of ours is reported: what this
      // save wrote is no longer in it.
      private void _flushActivitiesOnceSaved()
      {
         try
         {
            ActivityCenter.Flush();
         }
         catch (Exception ex) when (ex is not ExternalVaultReplacedException
            && DeferredPersistence.IsWriteFailure(ex))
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
         // only the first one flushes, tears down and raises DatabaseClosed.
         if (Interlocked.Exchange(ref _closed, 1) != 0)
         {
            return;
         }

         // A failed flush (I/O error, external replace) must still release the
         // file handle and the sibling .lock, otherwise the vault stays locked
         // until the process exits.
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
         finally
         {
            _notifyClosed(loginTimeoutReached);
         }
      }

      private void _flushOnClose(bool logCloseEvent)
      {
         if (logCloseEvent)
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

            // Seal + write while the private key is still available. Must run
            // before User is cleared below.
            ActivityCenter.Flush();
         }
         else
         {
            AutoSave.Clear(deleteFile: false);
            ActivityCenter.CancelPending();
         }
      }

      private void _teardownSession()
      {
         // Stop the session timer before tearing down the file handle: this both
         // blocks until any in-flight tick finishes and prevents future ticks
         // from operating on the disposed FileLocker.
         User?.StopTimer();

         // First: each waits for a deferred write already running, which still
         // needs the keys and the file released below.
         AutoSave.Dispose();
         ActivityCenter.Dispose();

         User = null;
         Username = string.Empty;
         Passkeys = [];
         lock (_alertScanGate)
         {
            _coreAlerts.Clear();
         }

         FileLocker.Dispose();
      }

      // Runs host code, possibly on the session timer thread (auto-logout), once
      // the vault is torn down: a throwing HistoryChanged subscriber cannot leave
      // the user decrypted, nor keep DatabaseClosed from the host.
      private void _notifyClosed(bool loginTimeoutReached)
      {
         try
         {
            // Drop undo/redo secret-bearing JSON with the session (never persisted).
            EditHistory.Clear();
         }
         finally
         {
            DatabaseClosed?.Invoke(this, new(loginTimeoutReached));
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
               // activity carries the post-merge username. Log before _save so
               // the event is sealed with that save and visible to Login's
               // alert scan (skip mid-login refresh below).
               Username = User.Username;
               ActivityCenter.AddActivity(itemId: string.Empty,
                  Username,
                  serviceName: null,
                  accountName: null,
                  fieldName: null,
                  fieldValue: null,
                  parentName: null,
                  eventType: _toActivityEventType(mergeAutoSave),
                  needsReview: true);
               _save(logSaveEvent: false, refreshAlerts: false);
               break;
            case AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile:
               AutoSave.ApplyChanges(deleteFile: false);
               User.NormalizeSettings();
               Username = User.Username;
               ActivityCenter.AddActivity(itemId: string.Empty,
                  Username,
                  serviceName: null,
                  accountName: null,
                  fieldName: null,
                  fieldValue: null,
                  parentName: null,
                  eventType: _toActivityEventType(mergeAutoSave),
                  needsReview: true);
               _saveActivities(rebuildStringActivities: false);
               break;
            case AutoSaveMergeBehavior.DontMergeAndRemoveAutoSaveFile:
               AutoSave.Clear(deleteFile: true);
               ActivityCenter.AddActivity(itemId: string.Empty,
                  Username,
                  serviceName: null,
                  accountName: null,
                  fieldName: null,
                  fieldValue: null,
                  parentName: null,
                  eventType: _toActivityEventType(mergeAutoSave),
                  needsReview: true);
               break;
            case AutoSaveMergeBehavior.DontMergeAndKeepAutoSaveFile:
            default:
               ActivityCenter.AddActivity(itemId: string.Empty,
                  Username,
                  serviceName: null,
                  accountName: null,
                  fieldName: null,
                  fieldValue: null,
                  parentName: null,
                  eventType: _toActivityEventType(mergeAutoSave),
                  needsReview: true);
               break;
         }
      }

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
