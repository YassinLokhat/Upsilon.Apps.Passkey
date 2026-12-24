using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// Debounced, onion-encrypted list of unsaved <see cref="Change"/>s. Lock
   /// order when nested: AutoSave → ActivityCenter → FileLocker.
   /// </summary>
   internal sealed class AutoSave : IDisposable
   {
      internal IAutoSaveHost Host
      {
         get => field ?? throw new NullValueException(nameof(Host));
         set;
      }

      // Serialized to/from the autosave ZIP entry. All in-memory reads and writes
      // go through _gate so a deferred flush cannot enumerate a torn dictionary
      // while the UI thread mutates it.
      public Dictionary<string, List<Change>> Changes { get; set; } = [];

      // Serializes access to Changes across the UI thread (edits), a save, and
      // the DeferredPersistence timer / Flush path (disk writes). An edit also
      // changes the vault itself under it (see _record), so a save never reads a
      // half-made edit. Lock order when nested with ActivityCenter is always
      // AutoSave → ActivityCenter → FileLocker; never the reverse. A deferred
      // write takes its own lock before this one: never call _deferred.Flush or
      // Dispose while holding it.
      private readonly Lock _gate = new();

      // Field edits often arrive in bursts (typing, multi-property forms). Writing
      // the onion-encrypted ZIP entry on every keystroke is the dominant I/O cost
      // of an interactive session; coalesce them into one write after a short idle.
      private readonly DeferredPersistence _deferred;

      public AutoSave()
      {
         _deferred = new DeferredPersistence(_writeToDisk);
      }

      /// <summary>
      /// Stores a new value in the vault through <paramref name="apply"/> and
      /// records the change (see <see cref="_record"/>). An equal value is stored
      /// too, but there is no change to record.
      /// </summary>
      internal void UpdateValue<T>(string itemId,
         string fieldName,
         bool needsReview,
         T oldValue,
         T newValue,
         string readableValue,
         Action<T> apply) where T : notnull
      {
         if (!Host.SerializationCenter.AreDifferent(oldValue, newValue))
         {
            lock (_gate)
            {
               apply(newValue);
            }

            return;
         }

         Change change = new()
         {
            ActionType = ActivityEventType.ItemUpdated,
            ItemId = itemId,
            FieldName = fieldName,
            OldValue = oldValue.SerializeWith(Host.SerializationCenter),
            NewValue = newValue.SerializeWith(Host.SerializationCenter),
         };

         _record(change, readableValue, needsReview, () => apply(newValue), isReplay: false);
      }

      /// <summary>
      /// Adds an item to the vault through <paramref name="apply"/> and records
      /// the change. <paramref name="itemId"/> is the item it is added to.
      /// </summary>
      internal void AddValue<T>(string itemId,
         string readableValue,
         bool needsReview,
         T value,
         Action<T> apply) where T : notnull
         => _recordItem(ActivityEventType.ItemAdded, itemId, readableValue, needsReview, value, apply);

      /// <summary>
      /// Removes an item from the vault through <paramref name="apply"/> and
      /// records the change. <paramref name="itemId"/> is the item it is removed
      /// from.
      /// </summary>
      internal void DeleteValue<T>(string itemId,
         string readableValue,
         bool needsReview,
         T value,
         Action<T> apply) where T : notnull
         => _recordItem(ActivityEventType.ItemDeleted, itemId, readableValue, needsReview, value, apply);

      /// <summary>
      /// Undo and redo: applies <paramref name="change"/> to the vault through
      /// <paramref name="apply"/> and records it like any other edit.
      /// </summary>
      internal void Replay(Change change, string readableValue, bool needsReview, Action apply)
         => _record(change, readableValue, needsReview, apply, isReplay: true);

      private void _recordItem<T>(ActivityEventType action,
         string itemId,
         string readableValue,
         bool needsReview,
         T value,
         Action<T> apply) where T : notnull
      {
         Change change = new()
         {
            ActionType = action,
            ItemId = itemId,
            NewValue = value.SerializeWith(Host.SerializationCenter),
         };

         _record(change, readableValue, needsReview, () => apply(value), isReplay: false);
      }

      private enum ChangeMergeResult
      {
         Recorded,
         Cancelled,
      }

      /// <summary>
      /// Changes the vault through <paramref name="apply"/> and records the
      /// change, as one step for a save running on another thread (see
      /// <see cref="CommitAndClear"/>): the file it writes holds the new value, or
      /// the change stays pending. In two steps, a save in between would write the
      /// old value and drop the change, and the edit would never reach the file.
      /// </summary>
      private void _record(Change change, string readableValue, bool needsReview, Action apply, bool isReplay)
      {
         string changeKey = $"{change.ItemId}\t{change.FieldName}";
         string? username;
         string? serviceName;
         string? accountName;
         string? parentName;
         ChangeMergeResult mergeResult;

         lock (_gate)
         {
            // Before anything changes: a closed vault refuses the edit here. The
            // write this plans takes _gate, so it finds the change recorded.
            // Schedule waits for nothing: DeferredPersistence calls no one while
            // it holds its own gate.
            _deferred.Schedule();

            // The activity names the item as it was before an edit, and as an
            // undo or a redo leaves it.
            if (isReplay)
            {
               apply();
            }

            Host.ResolveActivityNames(change.ItemId, change.ActionType, out username, out serviceName, out accountName, out parentName);

            if (!isReplay)
            {
               apply();
            }

            change.Index = DateTime.Now.Ticks;

            if (!Changes.ContainsKey(changeKey))
            {
               Changes[changeKey] = [];
            }

            mergeResult = _mergeChanges(changeKey, change);
         }

         // Field edits coalesce both Changes and activities: keep one ItemUpdated
         // row per (item, field) while typing, and drop it entirely on a full
         // revert (OldValue == NewValue after merge). Password stays
         // validate-to-commit in the UI, so its activities are left alone.
         if (mergeResult == ChangeMergeResult.Cancelled)
         {
            if (!string.Equals(change.FieldName, "Password", StringComparison.Ordinal))
            {
               Host.CancelPendingItemUpdatedActivity(change.ItemId, change.FieldName);
            }

            Host.NotifyEditHistory(change, ChangeMergeKind.Cancelled, readableValue, needsReview);
            return;
         }

         Host.NotifyEditHistory(change, ChangeMergeKind.Recorded, readableValue, needsReview);

         // ActivityCenter takes its own gate; we deliberately do not hold _gate
         // here so RSA encrypt + activity insert cannot stall an autosave flush.
         Host.AddActivity(itemId: change.ItemId,
            username,
            serviceName,
            accountName,
            change.FieldName,
            fieldValue: readableValue,
            parentName,
            eventType: change.ActionType,
            needsReview);
      }

      // Caller must hold _gate.
      private ChangeMergeResult _mergeChanges(string changeKey, Change currentChange)
      {
         Change? lastUpdate = Changes[changeKey].LastOrDefault(x => x.ActionType == ActivityEventType.ItemUpdated);

         if (currentChange.ActionType != ActivityEventType.ItemUpdated
            || lastUpdate is null)
         {
            Changes[changeKey].Add(currentChange);
            return ChangeMergeResult.Recorded;
         }

         _ = Changes[changeKey].Remove(lastUpdate);

         // AddAccount seeds Password with an empty OldValue + string NewValue.
         // A later dictionary commit must keep its own OldValue baseline so Undo
         // can restore the previous Passwords map.
         bool inheritOldValue = currentChange.FieldName != nameof(Account.Password)
            || !EditHistory.IsEmptyPasswordSeedOldValue(lastUpdate.OldValue)
            || EditHistory.IsEmptyPasswordSeedOldValue(currentChange.OldValue);

         if (inheritOldValue)
         {
            currentChange.OldValue = lastUpdate.OldValue;
         }

         if (currentChange.OldValue != currentChange.NewValue)
         {
            Changes[changeKey].Add(currentChange);
            return ChangeMergeResult.Recorded;
         }

         if (Changes[changeKey].Count == 0)
         {
            _ = Changes.Remove(changeKey);
         }

         return ChangeMergeResult.Cancelled;
      }

      internal void ApplyChanges(bool deleteFile)
      {
         List<Change> changes;

         lock (_gate)
         {
            changes = [.. Changes.Values.SelectMany(x => x).OrderBy(x => x.Index)];
         }

         foreach (Change change in changes)
         {
            Host.ApplyChange(change);
         }

         if (deleteFile)
         {
            Clear(deleteFile: true);
         }
      }

      internal bool Any() => Any(string.Empty);

      internal bool Any(string itemId)
      {
         lock (_gate)
         {
            return Changes.Any(x => x.Key.StartsWith(itemId, StringComparison.Ordinal));
         }
      }

      internal bool Any(string itemId, string fieldName)
      {
         lock (_gate)
         {
            return Changes.Any(x => x.Key == $"{itemId}\t{fieldName}");
         }
      }

      /// <summary>
      /// Forces any debounced autosave write to disk. Must be called before Close
      /// when <see cref="Any"/> is true so the recovery file survives the session.
      /// </summary>
      internal void Flush() => _deferred.Flush();

      /// <summary>
      /// Runs <paramref name="commit"/>, which writes the vault and removes the
      /// autosave entry, with the pending changes held: a deferred flush cannot
      /// write the entry again meanwhile, possibly sealed with keys the vault no
      /// longer uses, and no edit changes the vault being written. The changes
      /// are dropped once <paramref name="commit"/> returns; when it throws, they
      /// are kept and flushed as usual.
      /// </summary>
      internal void CommitAndClear(Action commit)
      {
         // Lock order AutoSave → FileLocker, as in _writeToDisk. A flush waiting
         // on _gate finds no change left once the commit is done; an edit waiting
         // on it is made after the commit, and stays pending.
         lock (_gate)
         {
            commit();
            Changes.Clear();
         }
      }

      internal void Clear(bool deleteFile)
      {
         // Cancel first so a timer that has not yet entered _writeToDisk drops
         // its dirty flag; _writeToDisk still re-checks emptiness under _gate.
         _deferred.Cancel();

         lock (_gate)
         {
            Changes.Clear();
         }

         if (deleteFile
            && Host.AutoSaveEntryExists())
         {
            Host.DeleteAutoSaveEntry();
         }
      }

      public void Dispose() => _deferred.Dispose();

      private void _writeToDisk()
      {
         // Hold _gate across serialize + ZIP write so Changes cannot be mutated
         // mid-enumeration. FileLocker has its own re-entrant gate; lock order is
         // AutoSave → FileLocker.
         lock (_gate)
         {
            // A timer flush can race with Clear (e.g. during Save). If the pending
            // changes were discarded, do not recreate the autosave ZIP entry.
            if (Changes.Count == 0)
            {
               return;
            }

            Host.SaveAutoSave(this);
         }
      }
   }
}
