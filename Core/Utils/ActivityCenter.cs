using System.Text.Encodings.Web;
using System.Text.Json.Serialization;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Tamper-evident activity log: RSA-hybrid per record, seal on save while
   /// logged in, deferred ZIP writes. See SECURITY.md ("Activity-log integrity").
   /// </summary>
   internal sealed class ActivityCenter : IDisposable
   {
      internal IActivityHost Host
      {
         get => field ?? throw new NullValueException(nameof(Host));
         set;
      }

      // In-memory decrypted view. Mutated on the UI thread and read by warning
      // scans / Flush; always accessed under _gate.
      internal List<IActivity> Activities = [];

      // Serialized ciphertexts (and seal metadata below). Same gate as Activities
      // so a deferred persist never snapshots a torn list.
      [JsonConverter(typeof(ActivityRowsConverter))]
      public List<string> ActivityList { get; set; } = [];

      // Deliberately no cleartext Username on this envelope: the activity ZIP
      // entry is readable without passkeys. Identity belongs in the onion-wrapped
      // database (and inside RSA-hybrid event payloads), not in this metadata.

      public string PublicKey { get; set; } = string.Empty;

      // Tamper-evidence for the activity log. The log must accept entries even
      // when no user is logged in (e.g. failed logins), so writing uses only the
      // public key and cannot be protected by a secret. Instead, on every save
      // made while a user is logged in, the current log is sealed with an RSA
      // signature over its entries (see _seal). Ciphertexts are produced once at
      // AddActivity time; a sealed persist re-encrypts only when retention
      // pruning drops rows or when NeedsReview was edited in memory. SealedCount
      // records how many entries that signature covers; entries appended before
      // the next login form an unsealed tail. Verification (see VerifyIntegrity)
      // then detects any modification, forgery, reordering, key substitution or
      // rollback of the sealed portion.
      public string Signature { get; set; } = string.Empty;

      public int SealedCount { get; set; }

      // Protects Activities, ActivityList, Signature, SealedCount, and the
      // PublicKey reads used while mutating those collections. Lock order when
      // nested: AutoSave → ActivityCenter → FileLocker. A deferred write takes
      // its own lock before this one: never call _deferred.Flush or Dispose while
      // holding it.
      private readonly Lock _gate = new();

      // Each AddActivity used to rewrite the ZIP activity entry (and RSA-sign it
      // when logged in). Bursts of edits therefore paid N full archive writes.
      // While a user is logged in we coalesce those into one flush; pre-login
      // events still write immediately so failed-login / open audits survive a
      // crash before the session starts.
      private readonly DeferredPersistence _deferred;

      // Protected by _gate.
      private bool _disposed;

      public ActivityCenter()
      {
         // Deferred ZIP writes must not seal: sealing after ~500 ms idle mid-typing
         // would freeze partial ItemUpdated rows and break field coalescing. Seal
         // only on explicit Save / Flush (database save, logout).
         _deferred = new DeferredPersistence(() => _persist(rebuildStringActivities: false, seal: false));
      }

      /// <summary>
      /// Refuses a stored log that would exceed the size limit once written again.
      /// A session never writes one, but a forged file of a few KB can hold it:
      /// opening the vault, which adds a row to the log, would take gigabytes.
      /// </summary>
      /// <exception cref="CorruptedSourceException">The log is over the limit, or has no rows, not even an empty list.</exception>
      internal void EnsureWithinBudget()
      {
         if (ActivityList is null)
         {
            throw new CorruptedSourceException("Activity log has no list of entries.");
         }

         if (GetWrittenLength() > ResourceBudgets.MaxEntryDecodedBytes)
         {
            throw new CorruptedSourceException(
               $"Activity log exceeds the maximum of {ResourceBudgets.MaxEntryDecodedBytes} bytes once written again.");
         }
      }

      /// <summary>
      /// Length of the log in the JSON a session writes, where a character such as
      /// '+' takes six, and each row its own line.
      /// </summary>
      internal long GetWrittenLength()
      {
         Span<char> written = stackalloc char[1024];
         long length = 0;

         lock (_gate)
         {
            foreach (string text in ActivityList.Prepend(Signature).Prepend(PublicKey))
            {
               // A line break, four spaces, two quotes and a comma.
               length += 8;

               ReadOnlySpan<char> left = text;
               while (!left.IsEmpty)
               {
                  _ = JavaScriptEncoder.Default.Encode(left, written, out int charsRead, out int charsWritten);
                  left = left[charsRead..];
                  length += charsWritten;
               }
            }
         }

         return length;
      }

      internal void AddActivity(string itemId,
         string? username,
         string? serviceName,
         string? accountName,
         string? fieldName,
         string? fieldValue,
         string? parentName,
         ActivityEventType eventType,
         bool needsReview)
      {
         Activity activity = new(DateTime.Now.Ticks,
            itemId,
            username,
            serviceName,
            accountName,
            fieldName,
            fieldValue,
            parentName,
            eventType,
            needsReview);

         // Capture the public key under the gate, encrypt outside it, then insert
         // both plaintext and ciphertext atomically. Holding _gate across RSA
         // would stall concurrent Flush/warning reads for no consistency gain.
         string publicKey;
         lock (_gate)
         {
            publicKey = PublicKey;
         }

         string encrypted = Host.EncryptActivity(activity.ToString(), publicKey);

         bool flushImmediately;
         lock (_gate)
         {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Live field bindings fire ItemUpdated on every keystroke. Mirror
            // AutoSave._mergeChanges: keep a single unsealed row per (item, field)
            // so the audit log does not grow with typing. Sealed entries are never
            // rewritten (tamper-evidence). Password is excluded: it is committed
            // only on explicit validation, and create-time vs later password
            // changes must remain distinct audit rows.
            if (eventType == ActivityEventType.ItemUpdated
               && fieldName is not null
               && !string.Equals(fieldName, "Password", StringComparison.Ordinal))
            {
               _ = _removeUnsealedItemUpdated_NoLock(itemId, fieldName);
            }

            Activities.Insert(0, activity);
            ActivityList.Insert(0, encrypted);
            flushImmediately = !Host.IsLoggedIn;
         }

         if (flushImmediately)
         {
            // No session yet: flush now so the audit trail is on disk even if the
            // process dies before Login (failed attempts, DatabaseOpened, …).
            try
            {
               Save(rebuildStringActivities: false);
            }
            catch (VaultFullException ex)
            {
               // The vault opens all the same: only a session can make room in it.
               // The entry stays pending.
               System.Diagnostics.Trace.TraceWarning($"An activity could not be written before the login: {ex.Message}");
            }
         }
         else
         {
            _deferred.Schedule();
         }
      }

      /// <summary>
      /// Removes the unsealed <see cref="ActivityEventType.ItemUpdated"/> entry
      /// for <paramref name="itemId"/>/<paramref name="fieldName"/> when AutoSave
      /// cancels a coalesced edit (value restored to its pre-edit OldValue).
      /// </summary>
      internal void CancelPendingItemUpdated(string itemId, string fieldName)
      {
         bool removed;

         lock (_gate)
         {
            ObjectDisposedException.ThrowIf(_disposed, this);

            removed = _removeUnsealedItemUpdated_NoLock(itemId, fieldName);
         }

         if (removed)
         {
            _deferred.Schedule();
         }
      }

      // Caller must hold _gate. Returns true when an entry was dropped.
      private bool _removeUnsealedItemUpdated_NoLock(string itemId, string fieldName)
      {
         int unsealedCount = ActivityList.Count - SealedCount;

         for (int i = 0; i < unsealedCount; i++)
         {
            if (Activities[i] is not Activity candidate
               || candidate.EventType != ActivityEventType.ItemUpdated
               || candidate.ItemId != itemId
               || candidate.FieldName != fieldName)
            {
               continue;
            }

            Activities.RemoveAt(i);
            ActivityList.RemoveAt(i);
            return true;
         }

         return false;
      }

      /// <summary>
      /// Decrypts the stored log into <see cref="Activities"/>, one row per stored
      /// entry and in the same order. An entry that cannot be read becomes an
      /// <see cref="Activity.Unreadable"/> row in <paramref name="username"/>'s
      /// name, so both lists stay aligned and the entry is never dropped silently.
      /// </summary>
      internal void LoadStringActivities(string? username)
      {
         if (!Host.IsLoggedIn)
         {
            lock (_gate)
            {
               Activities.Clear();
            }

            return;
         }

         // Snapshot ciphertexts under the gate, decrypt outside (RSA is slow and
         // must not block AddActivity / Flush), then publish the result under the
         // gate again. Authenticity of the sealed portion is asserted separately
         // by VerifyIntegrity, which does not need to decrypt anything.
         string[] encryptedSnapshot;
         lock (_gate)
         {
            encryptedSnapshot = [.. ActivityList];
         }

         if (encryptedSnapshot.Length > ResourceBudgets.MaxActivityEntries)
         {
            throw new CorruptedSourceException(
               $"Activity log has {encryptedSnapshot.Length} entries; at most {ResourceBudgets.MaxActivityEntries} are allowed.");
         }

         // Preserve ActivityList order (newest-first). AsOrdered keeps that
         // sequence across parallel decrypts; sorting by DateTime alone was
         // unstable when several entries shared the same tick. Every stored entry
         // yields one row: index i of Activities must stay the row of index i of
         // ActivityList, which the unsealed-row coalescing and the NeedsReview
         // rewrite rely on. FullyBuffered: a thread would otherwise stop after a
         // few thousand rows to wait for the ones before them, and a long log
         // would be read by one thread at a time.
         long foundTicks = DateTime.Now.Ticks;
         List<IActivity> decrypted = [.. encryptedSnapshot.AsParallel()
            .AsOrdered()
            .Select(x => _tryRead(x) ?? Activity.Unreadable(x, username, foundTicks))
            .WithMergeOptions(ParallelMergeOptions.FullyBuffered)];

         lock (_gate)
         {
            ObjectDisposedException.ThrowIf(_disposed, this);

            Activities = decrypted;
         }
      }

      private Activity? _tryRead(string encryptedActivity)
      {
         try
         {
            Activity activity = new(Host.DecryptActivity(encryptedActivity));

            // Anyone can encrypt an entry with the public key, so a decryptable
            // one can still carry ticks no DateTime can hold.
            return activity.DateTimeTicks >= DateTime.MinValue.Ticks
               && activity.DateTimeTicks <= DateTime.MaxValue.Ticks
               ? activity
               : null;
         }
         catch (Exception ex)
            when (ex is CorruptedSourceException
            or WrongPasswordException
            or NullValueException
            or ArgumentException
            or FormatException
            or OverflowException)
         {
            // An entry that cannot be decrypted (e.g. one forged with a different
            // key) or parsed must not abort login; authenticity of the sealed
            // portion is asserted separately by VerifyIntegrity. The caller keeps
            // it as an Unreadable row; we still trace the failure for diagnosis.
            System.Diagnostics.Trace.TraceWarning($"Activity entry could not be read: {ex}");
            return null;
         }
      }

      /// <summary>
      /// Verifies that the sealed portion of the log has not been tampered with.
      /// Requires a logged-in user (the private key anchors the check). Never
      /// throws: returns <see langword="false"/> when tampering is detected.
      /// </summary>
      internal bool VerifyIntegrity()
      {
         if (!Host.IsLoggedIn)
         {
            throw new NullValueException("User");
         }

         int watermark = Host.ActivitySealWatermark;
         string signature;
         int sealedCount;
         int activityCount;
         string publicKey;
         string canonical;

         lock (_gate)
         {
            signature = Signature;
            sealedCount = SealedCount;
            activityCount = ActivityList.Count;
            publicKey = PublicKey;

            // A brand-new database before its first save has nothing sealed yet.
            if (watermark == 0 && string.IsNullOrEmpty(signature))
            {
               return true;
            }

            // The database (which is tamper-proof) records that the log was sealed,
            // but the signature is now gone: a downgrade/strip attempt.
            if (string.IsNullOrEmpty(signature))
            {
               return false;
            }

            // Fewer sealed entries than the trusted database recorded, or a list
            // shorter than its own sealed count: truncation/rollback.
            if (sealedCount < watermark || activityCount < sealedCount)
            {
               return false;
            }

            canonical = _canonicalSealedContent_NoLock();
         }

         // The public key stored in the (unencrypted) log must be the one that
         // belongs to the private key held in the encrypted database. This
         // defeats an attacker swapping in their own key pair. RSA verify runs
         // outside the gate.
         string trustedPublicKey = Host.GetTrustedPublicKey();
         return trustedPublicKey == publicKey && Host.VerifySeal(canonical, signature, trustedPublicKey);
      }

      /// <summary>
      /// Puts the public key of the vault's own key pair back into the log when
      /// the log holds another one. Every entry is encrypted with the log's public
      /// key: a substituted key left in place would hand each later entry, the
      /// tampering alert included, to whoever holds the matching private key.
      /// Requires a logged-in user. Call it right after login, before anything
      /// is written, and report a key that had to be put back as tampering:
      /// <see cref="VerifyIntegrity"/> then checks the seal with the vault's key.
      /// </summary>
      /// <returns><see langword="true"/> when the key had to be put back.</returns>
      internal bool RestoreTrustedPublicKey()
      {
         if (!Host.IsLoggedIn)
         {
            throw new NullValueException("User");
         }

         string trustedPublicKey = Host.GetTrustedPublicKey();

         lock (_gate)
         {
            if (PublicKey == trustedPublicKey)
            {
               return false;
            }

            PublicKey = trustedPublicKey;
            return true;
         }
      }

      /// <summary>
      /// Snapshot of activities newest-first for UI / public API consumers.
      /// Insertion order is already newest-first; do not re-sort by DateTime
      /// (ties would be unstable).
      /// </summary>
      internal IActivity[] GetActivitiesOrdered()
      {
         lock (_gate)
         {
            return [.. Activities];
         }
      }

      /// <summary>
      /// Snapshot of activities that still need user review (warning scan).
      /// </summary>
      internal IActivity[] GetActivitiesNeedingReview()
      {
         lock (_gate)
         {
            return [.. Activities.Where(x => x.NeedsReview)];
         }
      }

      /// <summary>
      /// Current seal watermark, safe to read while a flush may be in progress.
      /// </summary>
      internal int GetSealedCount()
      {
         lock (_gate)
         {
            return SealedCount;
         }
      }

      /// <summary>
      /// Forces any debounced activity write to disk and seals the log. Must run
      /// while the user is still available so the seal can be (re)computed
      /// (database save, logout).
      /// </summary>
      internal void Flush() => Save(rebuildStringActivities: false);

      /// <summary>
      /// Drops a pending debounced write without touching the disk.
      /// </summary>
      internal void CancelPending() => _deferred.Cancel();

      /// <summary>
      /// Writes a pending debounced append now, unsealed, exactly as the timer
      /// would have done. Sealing stays reserved for Save and Close.
      /// </summary>
      internal void FlushPending() => _deferred.Flush();

      /// <summary>
      /// Writes and seals the log now, in place of any debounced write. When it
      /// cannot be written, its entries stay pending: the timer, or the next
      /// flush, tries again.
      /// </summary>
      internal void Save(bool rebuildStringActivities)
      {
         // Cancel the debounce timer without writing: in-memory Activities already
         // hold every AddActivity. Persist once with seal so Close/Save do not
         // leave an unsealed tail that a deferred (no-seal) write would have
         // produced.
         _deferred.Cancel();

         try
         {
            _persist(rebuildStringActivities, seal: true);
         }
         catch
         {
            _deferred.Schedule();
            throw;
         }
      }

      /// <summary>
      /// Drops a pending deferred write, once one already running has ended: only
      /// an explicit write still reaches the file. A closing vault calls it while
      /// it still has its user and its keys.
      /// </summary>
      internal void EndDeferredWrites() => _deferred.Dispose();

      /// <summary>
      /// Drops the decrypted rows, once a write already running has ended: the
      /// log only stays in the file, encrypted. Every later row is refused.
      /// </summary>
      public void Dispose()
      {
         _deferred.Dispose();

         lock (_gate)
         {
            _disposed = true;
            Activities.Clear();
         }
      }

      private void _persist(bool rebuildStringActivities, bool seal)
      {
         // Append path (deferred flushes): ActivityList already holds per-entry
         // ciphertexts from EncryptAsymmetrically at insert time; write the ZIP
         // without resealing so mid-typing ItemUpdated rows stay coalescable.
         // Explicit Save / Flush: optionally prune, rewrite dirty NeedsReview
         // rows, then seal, then write. FileLocker is taken inside the same
         // critical section (lock order: ActivityCenter → FileLocker).
         lock (_gate)
         {
            if (rebuildStringActivities && _removeOldActivities_NoLock())
            {
               _rebuildActivityList_NoLock();
               _clearPersistenceDirty_NoLock();
            }
            else if (seal)
            {
               _rewriteDirtyActivities_NoLock();
            }

            if (seal)
            {
               _seal_NoLock();
            }

            Host.SaveActivityLog(this);
         }
      }

      // Caller must hold _gate. Re-encrypts the current Activities view into
      // ActivityList, preserving in-memory order so the two lists stay aligned
      // (newest-first). Used after a prune that dropped rows.
      private void _rebuildActivityList_NoLock()
      {
         ActivityList.Clear();
         ActivityList.AddRange(Activities.Select(x => _encryptRow_NoLock((Activity)x)));
      }

      // Caller must hold _gate. An Unreadable row keeps its stored ciphertext
      // while it needs review: it cannot be re-encrypted, and dropping it would
      // erase the trace of the tampering. Once reviewed, the row is persisted
      // as the readable alert it stands for.
      private string _encryptRow_NoLock(Activity activity)
      {
         if (activity.UnreadableCiphertext is { } ciphertext
            && activity.NeedsReview)
         {
            return ciphertext;
         }

         string encrypted = Host.EncryptActivity(activity.ToString(), PublicKey);
         activity.UnreadableCiphertext = null;
         return encrypted;
      }

      // Caller must hold _gate. Re-encrypts only rows whose NeedsReview flag
      // changed since the ciphertext was produced. Must run before a seal so
      // the signature covers the updated payloads.
      private void _rewriteDirtyActivities_NoLock()
      {
         // Before login, Activities holds only this session's rows, not the
         // stored log: rebuilding the log from them would drop every other
         // entry. Once logged in, both lists always hold the same rows.
         if (Activities.Count != ActivityList.Count)
         {
            return;
         }

         for (int i = 0; i < Activities.Count; i++)
         {
            if (Activities[i] is not Activity activity || !activity.PersistenceDirty)
            {
               continue;
            }

            ActivityList[i] = _encryptRow_NoLock(activity);
            activity.PersistenceDirty = false;
         }
      }

      // Caller must hold _gate.
      private void _clearPersistenceDirty_NoLock()
      {
         foreach (Activity activity in Activities.Where(x => x is Activity).Cast<Activity>())
         {
            activity.PersistenceDirty = false;
         }
      }

      // Caller must hold _gate.
      private void _seal_NoLock()
      {
         // Sealing needs the private key, which is only available once a user is
         // logged in. Activities appended before login grow an unsealed tail
         // that is sealed by the next save after a successful login.
         if (!Host.IsLoggedIn)
         {
            return;
         }

         SealedCount = ActivityList.Count;
         Signature = Host.SignSeal(_canonicalSealedContent_NoLock());
      }

      // Caller must hold _gate.
      private string _canonicalSealedContent_NoLock()
      {
         // Entries are stored newest-first, so the sealed set (everything that
         // existed at the last seal) is the tail; anything prepended afterwards
         // is the unsealed part and is excluded here.
         IEnumerable<string> sealedEntries = ActivityList.Skip(ActivityList.Count - SealedCount);

         return string.Join("\n", [$"{SealedCount}", PublicKey, .. sealedEntries]);
      }

      // Caller must hold _gate. Returns true when at least one entry was dropped
      // so the caller knows ActivityList must be rebuilt to match.
      private bool _removeOldActivities_NoLock()
      {
         if (!Host.IsLoggedIn
            || Host.ActivityRetentionMonths <= 0)
         {
            return false;
         }

         // Bounded again: AddMonths throws below DateTime.MinValue.
         int months = Math.Min(Host.ActivityRetentionMonths, ISettings.MaxNumberOfMonthActivitiesToKeep);
         DateTime limitDate = DateTime.Now.AddMonths(-months).Date.AddDays(-DateTime.Now.Day + 1);
         int before = Activities.Count;
         Activities = [.. Activities.Where(x => x.DateTime >= limitDate || x.NeedsReview)];
         return Activities.Count != before;
      }
   }
}
