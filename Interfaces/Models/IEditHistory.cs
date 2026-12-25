namespace Upsilon.Apps.Passkey.Interfaces.Models
{
   /// <summary>
   /// Session-scoped undo/redo stack for vault edits. Cleared on
   /// <see cref="IDatabase.Close"/>; never persisted to the <c>.pku</c>.
   /// </summary>
   /// <remarks>
   /// Undoing a step gives back the value its edit replaced, whether it was saved
   /// or not. What is typed in one field is one step, until an edit elsewhere, a
   /// save, an undo or a redo. Each validated password is a step of its own;
   /// adding an account with its passwords is one step. A service or an account
   /// that was deleted comes back at its place in the list. The username and the
   /// passkeys are not recorded.
   /// <see cref="Undo"/> and <see cref="Redo"/> may replace services and
   /// accounts with new instances under the same <see cref="IItem.ItemId"/>:
   /// hosts must look items up by id again afterwards.
   /// </remarks>
   public interface IEditHistory
   {
      bool CanUndo { get; }

      bool CanRedo { get; }

      void Undo();

      void Redo();

      /// <summary>
      /// Drops undo and redo stacks. Called automatically when the vault session ends.
      /// </summary>
      void Clear();

      /// <summary>
      /// Raised after <see cref="Undo"/>, <see cref="Redo"/>, <see cref="Clear"/>,
      /// or when a new user edit is recorded.
      /// </summary>
      event EventHandler? HistoryChanged;
   }
}
