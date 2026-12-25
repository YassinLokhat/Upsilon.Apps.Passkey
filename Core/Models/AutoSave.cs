using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// Debounced, onion-encrypted list of unsaved <see cref="Change"/>s. Lock
   /// order when nested: AutoSave → ActivityCenter → FileLocker, or AutoSave →
   /// EditHistory.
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
      // AutoSave → ActivityCenter → FileLocker, and with EditHistory, AutoSave →
      // EditHistory; never the reverse. A deferred write takes its own lock before
      // this one: never call _deferred.Flush or Dispose while holding it.
      private readonly Lock _gate = new();

      // Field edits often arrive in bursts (typing, multi-property forms). Writing
      // the onion-encrypted ZIP entry on every keystroke is the dominant I/O cost
      // of an interactive session; coalesce them into one write after a short idle.
      private readonly DeferredPersistence _deferred;

      // Number of the last recorded change. A replay follows these numbers, not
      // the clock: one that goes back between two edits (end of daylight saving
      // time, another time zone) would replay a change before the one that adds
      // its item, and fail the login.
      private long _lastIndex;

      public AutoSave()
      {
         _deferred = new DeferredPersistence(_writeToDisk);
      }

      /// <summary>
      /// Stores a new value in the vault through <paramref name="apply"/> and
      /// records the change (see <see cref="_record"/>). An equal value is stored
      /// too, but there is no change to record. A change that only completes
      /// another edit, such as the password an account is added with, is not
      /// <paramref name="undoable"/>: undoing that edit undoes both.
      /// </summary>
      internal void UpdateValue<T>(string itemId,
         string fieldName,
         bool needsReview,
         T oldValue,
         T newValue,
         string readableValue,
         Action<T> apply,
         bool undoable = true) where T : notnull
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

         _record(change, readableValue, needsReview, () => apply(newValue), isReplay: false, undoable);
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
         => _recordItem(ActivityEventType.ItemAdded, itemId, readableValue, needsReview, value, _ => apply(value));

      /// <summary>
      /// Removes an item from the vault through <paramref name="apply"/>, which
      /// returns the place it had, and records the change.
      /// <paramref name="itemId"/> is the item it is removed from.
      /// </summary>
      internal void DeleteValue<T>(string itemId,
         string readableValue,
         bool needsReview,
         T value,
         Func<T, int> apply) where T : notnull
         => _recordItem(ActivityEventType.ItemDeleted, itemId, readableValue, needsReview, value, change => change.Position = apply(value));

      /// <summary>
      /// Undo and redo: applies <paramref name="change"/> to the vault through
      /// <paramref name="apply"/> and records it like any other edit, except in
      /// the history, which moves the step itself.
      /// </summary>
      internal void Replay(Change change, string readableValue, bool needsReview, Action apply)
         => _record(change, readableValue, needsReview, apply, isReplay: true, undoable: false);

      private void _recordItem<T>(ActivityEventType action,
         string itemId,
         string readableValue,
         bool needsReview,
         T value,
         Action<Change> apply) where T : notnull
      {
         Change change = new()
         {
            ActionType = action,
            ItemId = itemId,
            NewValue = value.SerializeWith(Host.SerializationCenter),
         };

         _record(change, readableValue, needsReview, () => apply(change), isReplay: false, undoable: true);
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
      private void _record(Change change, string readableValue, bool needsReview, Action apply, bool isReplay, bool undoable)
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

            change.Index = _nextIndex();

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

            _notifyEditHistory(change, readableValue, needsReview, undoable);
            return;
         }

         _notifyEditHistory(change, readableValue, needsReview, undoable);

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

      private void _notifyEditHistory(Change change, string readableValue, bool needsReview, bool undoable)
      {
         if (undoable)
         {
            Host.NotifyEditHistory(change, readableValue, needsReview);
         }
      }

      // Caller must hold _gate. The first number continues after the changes read
      // back from the file: they are numbered again, in the same order, whatever
      // they were numbered with (a timestamp, in earlier versions).
      private long _nextIndex()
      {
         if (_lastIndex == 0)
         {
            foreach (Change change in _changesInOrder())
            {
               change.Index = ++_lastIndex;
            }
         }

         return ++_lastIndex;
      }

      // Caller must hold _gate.
      private List<Change> _changesInOrder()
         => [.. Changes.Values.SelectMany(static x => x).OrderBy(static x => x.Index)];

      // Caller must hold _gate. Keeps one update per field: its last value, and
      // the saved one as OldValue. It is a copy, because the edit history needs
      // the value currentChange replaced.
      private ChangeMergeResult _mergeChanges(string changeKey, Change currentChange)
      {
         List<Change> changes = Changes[changeKey];
         Change? lastUpdate = changes.LastOrDefault(x => x.ActionType == ActivityEventType.ItemUpdated);

         if (currentChange.ActionType != ActivityEventType.ItemUpdated
            || lastUpdate is null)
         {
            changes.Add(currentChange);
            return ChangeMergeResult.Recorded;
         }

         Change merged = new()
         {
            Index = currentChange.Index,
            ActionType = currentChange.ActionType,
            ItemId = currentChange.ItemId,
            FieldName = currentChange.FieldName,
            OldValue = lastUpdate.OldValue,
            NewValue = currentChange.NewValue,
         };

         _ = changes.Remove(lastUpdate);
         changes.Add(merged);

         if (_isPending(merged))
         {
            return ChangeMergeResult.Recorded;
         }

         // Back to its saved value, the field still belongs to the replay while
         // other changes wait: one of them may hold the value it had in between
         // (its whole account list, when an account was moved meanwhile). Once
         // nothing is left to save, nothing stays, in the file either (see
         // _writeToDisk).
         if (!Changes.Values.Any(static x => x.Any(_isPending)))
         {
            Changes.Clear();
         }

         return ChangeMergeResult.Cancelled;
      }

      // False for a field put back to its saved value: it is only there for the
      // replay (see _mergeChanges).
      private static bool _isPending(Change change)
         => change.ActionType != ActivityEventType.ItemUpdated
            || change.OldValue != change.NewValue;

      internal void ApplyChanges(bool deleteFile)
      {
         List<Change> changes;

         lock (_gate)
         {
            changes = _changesInOrder();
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
            return Changes.Any(x => x.Key.StartsWith(itemId, StringComparison.Ordinal)
               && x.Value.Any(_isPending));
         }
      }

      internal bool Any(string itemId, string fieldName)
      {
         lock (_gate)
         {
            return Changes.TryGetValue($"{itemId}\t{fieldName}", out List<Change>? changes)
               && changes.Any(_isPending);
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

      /// <summary>
      /// Ends the deferred writes, once one already running is done, and drops
      /// the changes: they hold values in clear, passwords included. Every later
      /// edit is refused.
      /// </summary>
      public void Dispose()
      {
         _deferred.Dispose();

         lock (_gate)
         {
            Changes.Clear();
         }
      }

      private void _writeToDisk()
      {
         // Hold _gate across serialize + ZIP write so Changes cannot be mutated
         // mid-enumeration. FileLocker has its own re-entrant gate; lock order is
         // AutoSave → FileLocker.
         lock (_gate)
         {
            if (Changes.Count != 0)
            {
               Host.SaveAutoSave(this);
            }
            // Every change was undone: the values the entry still holds must not
            // stay in the file. After a save, which removes the entry itself, a
            // timer flush that raced with it finds nothing to do.
            else if (Host.AutoSaveEntryExists())
            {
               Host.DeleteAutoSaveEntry();
            }
         }
      }
   }
}
