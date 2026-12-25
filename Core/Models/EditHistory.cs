using System.ComponentModel;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// Session-scoped compensating undo/redo stack. Entries hold the values of
   /// each <see cref="Change"/> before and after the edit (including
   /// secret-bearing JSON). Never persisted; cleared on vault close.
   /// </summary>
   internal sealed class EditHistory : IEditHistory
   {
      internal const int MaxDepth = 50;

      // Serializes stack mutations across concurrent UI/editor threads.
      // Never hold across Host.Replay (it takes the locks of the vault).
      private readonly Lock _gate = new();
      private readonly Stack<HistoryEntry> _undo = new();
      private readonly Stack<HistoryEntry> _redo = new();

      // True while the newest step takes in the next edits of its field.
      private bool _stepOpen;
      private bool _closed;

      internal IEditHistoryHost Host
      {
         get => field ?? throw new NullValueException(nameof(Host));
         set;
      }

      public bool CanUndo
      {
         get
         {
            lock (_gate)
            {
               return _undo.Count > 0;
            }
         }
      }

      public bool CanRedo
      {
         get
         {
            lock (_gate)
            {
               return _redo.Count > 0;
            }
         }
      }

      public event EventHandler? HistoryChanged;

      public void Undo()
      {
         HistoryEntry entry;

         lock (_gate)
         {
            if (_undo.Count == 0)
            {
               return;
            }

            entry = _undo.Pop();
            _stepOpen = false;
         }

         try
         {
            _apply(entry, undo: true);
         }
         finally
         {
            _push(_redo, entry);
         }

         HistoryChanged?.Invoke(this, EventArgs.Empty);
      }

      public void Redo()
      {
         HistoryEntry entry;

         lock (_gate)
         {
            if (_redo.Count == 0)
            {
               return;
            }

            entry = _redo.Pop();
            _stepOpen = false;
         }

         try
         {
            _apply(entry, undo: false);
         }
         finally
         {
            _push(_undo, entry);
         }

         HistoryChanged?.Invoke(this, EventArgs.Empty);
      }

      public void Clear()
      {
         bool raised;

         lock (_gate)
         {
            if (_undo.Count == 0
               && _redo.Count == 0)
            {
               return;
            }

            _undo.Clear();
            _redo.Clear();
            raised = true;
         }

         if (raised)
         {
            HistoryChanged?.Invoke(this, EventArgs.Empty);
         }
      }

      /// <summary>
      /// Drops both stacks for good when the session ends: an edit, an undo or a
      /// redo still running on another thread leaves nothing in them.
      /// </summary>
      internal void Close()
      {
         lock (_gate)
         {
            _closed = true;
         }

         Clear();
      }

      /// <summary>
      /// Ends the newest step: the next edit starts another one, even in the same
      /// field. A save calls it, so that undoing what was typed since brings the
      /// saved value back.
      /// </summary>
      internal void EndStep()
      {
         lock (_gate)
         {
            _stepOpen = false;
         }
      }

      /// <summary>
      /// Records an edit, which Undo reverts to the value it replaced
      /// (<see cref="Change.OldValue"/>). Successive edits of one field, as typing
      /// makes, are one step, until an edit elsewhere, an undo, a redo or a save;
      /// a step that comes back to the value it started from is dropped. A
      /// password is always a step of its own: it is validated, not typed into
      /// the vault. No-op for credential fields that must not be undoable.
      /// </summary>
      internal void Record(Change change, string readableValue, bool needsReview)
      {
         lock (_gate)
         {
            if (_closed)
            {
               return;
            }

            if (!_isUndoable(change))
            {
               _stepOpen = false;
               return;
            }

            string? before = change.OldValue;

            if (_stepOpen
               && _undo.TryPeek(out HistoryEntry? step)
               && step.TakesIn(change))
            {
               before = step.BeforeJson;
               _ = _undo.Pop();
            }

            _stepOpen = before != change.NewValue;

            if (_stepOpen)
            {
               _undo.Push(HistoryEntry.FromChange(change, before, readableValue, needsReview));
               _trimToMaxDepth();
            }

            _redo.Clear();
         }

         HistoryChanged?.Invoke(this, EventArgs.Empty);
      }

      private void _apply(HistoryEntry entry, bool undo)
      {
         Change change = entry.ToApplyChange(undo);
         Host.Replay(change, _readableForReplay(change, entry), entry.NeedsReview);
      }

      private void _push(Stack<HistoryEntry> stack, HistoryEntry entry)
      {
         lock (_gate)
         {
            if (!_closed)
            {
               stack.Push(entry);
            }
         }
      }

      // Caller must hold _gate.
      private void _trimToMaxDepth()
      {
         if (_undo.Count <= MaxDepth)
         {
            return;
         }

         // Stack enumerates newest-first; keep the newest MaxDepth entries.
         HistoryEntry[] newestFirst = [.. _undo];
         _undo.Clear();

         foreach (HistoryEntry entry in newestFirst.Take(MaxDepth).Reverse())
         {
            _undo.Push(entry);
         }
      }

      private static string _readableForReplay(Change change, HistoryEntry entry)
      {
         if (change.FieldName is nameof(Account.Password) or nameof(User.Passkeys))
         {
            return string.Empty;
         }

         if (change.ActionType is ActivityEventType.ItemAdded or ActivityEventType.ItemDeleted)
         {
            return entry.AfterReadable;
         }

         // Field updates: avoid echoing JSON/secrets into activity FieldValue.
         return string.Empty;
      }

      private static bool _isUndoable(Change change)
      {
         if (change.ActionType == ActivityEventType.ItemUpdated
            && change.ItemId.Length > 0
            && change.ItemId[0] == 'U'
            && change.FieldName is nameof(User.Username) or nameof(User.Passkeys))
         {
            return false;
         }

         return change.ActionType is ActivityEventType.ItemUpdated
            or ActivityEventType.ItemAdded
            or ActivityEventType.ItemDeleted;
      }

      private sealed class HistoryEntry
      {
         public required ActivityEventType ActionType { get; init; }
         public required string ItemId { get; init; }
         public required string FieldName { get; init; }
         public string? BeforeJson { get; init; }
         public required string AfterJson { get; init; }
         public required string AfterReadable { get; init; }
         public required bool NeedsReview { get; init; }
         public int? Position { get; init; }

         public static HistoryEntry FromChange(Change change, string? before, string readableValue, bool needsReview) => new()
         {
            ActionType = change.ActionType,
            ItemId = change.ItemId,
            FieldName = change.FieldName,
            BeforeJson = before,
            AfterJson = change.NewValue,
            AfterReadable = change.FieldName is nameof(Account.Password) or nameof(User.Passkeys)
               ? string.Empty
               : readableValue,
            NeedsReview = needsReview,
            Position = change.Position,
         };

         /// <summary>True when <paramref name="change"/> goes on typing in the field of this step.</summary>
         public bool TakesIn(Change change)
            => ActionType == ActivityEventType.ItemUpdated
               && change.ActionType == ActivityEventType.ItemUpdated
               && ItemId == change.ItemId
               && FieldName == change.FieldName
               && FieldName != nameof(Account.Password);

         public Change ToApplyChange(bool undo)
         {
            return ActionType switch
            {
               ActivityEventType.ItemUpdated => new Change
               {
                  ActionType = ActivityEventType.ItemUpdated,
                  ItemId = ItemId,
                  FieldName = FieldName,
                  OldValue = undo ? AfterJson : BeforeJson,
                  NewValue = undo
                     ? BeforeJson ?? string.Empty
                     : AfterJson,
               },
               ActivityEventType.ItemAdded => new Change
               {
                  ActionType = undo ? ActivityEventType.ItemDeleted : ActivityEventType.ItemAdded,
                  ItemId = ItemId,
                  FieldName = string.Empty,
                  OldValue = null,
                  NewValue = AfterJson,
               },
               ActivityEventType.ItemDeleted => new Change
               {
                  ActionType = undo ? ActivityEventType.ItemAdded : ActivityEventType.ItemDeleted,
                  ItemId = ItemId,
                  FieldName = string.Empty,
                  OldValue = null,
                  NewValue = AfterJson,
                  Position = Position,
               },
               _ => throw new InvalidEnumArgumentException(nameof(ActionType), (int)ActionType, typeof(ActivityEventType)),
            };
         }
      }
   }

   /// <summary>
   /// Narrow surface EditHistory needs from Database (avoids cs/coupled-types).
   /// </summary>
   internal interface IEditHistoryHost
   {
      /// <summary>
      /// Applies a change of the history to the vault, and records it in the
      /// autosave and the activity log like any other edit.
      /// </summary>
      void Replay(Change change, string readableValue, bool needsReview);
   }
}
