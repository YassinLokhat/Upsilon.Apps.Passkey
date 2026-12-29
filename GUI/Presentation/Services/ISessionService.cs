using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Tracks the open <see cref="IDatabase"/> for the whole UI and owns the
   /// lifetime of its <see cref="IVaultSource"/> (write-back, then dispose).
   /// </summary>
   internal interface ISessionService
   {
      /// <summary>The active database, or <c>null</c> when nobody is logged in.</summary>
      IDatabase? Database { get; }

      /// <summary>The active user, or <c>null</c> when no database is loaded or the user is not logged in.</summary>
      IUser? User { get; }

      /// <summary>Aggregates Core + host alerts and applies notify filters.</summary>
      AlertBroker Alerts { get; }

      /// <summary>Raised on the UI thread whenever <see cref="Database"/> or <see cref="User"/> changes.</summary>
      event EventHandler? SessionChanged;

      /// <summary>
      /// Raised on the UI thread after a write-back or a deletion that needs the user's
      /// attention. For a working copy (<see cref="IVaultSource.IsWorkingCopy"/>), after every
      /// one of them: its message is empty when there is nothing to say.
      /// </summary>
      event EventHandler<VaultWriteBackEventArgs>? WriteBackCompleted;

      /// <summary>
      /// Why the durable vault lacks the last changes of the open one, localized; empty when it
      /// has them. For a view that was not there yet when <see cref="WriteBackCompleted"/> told
      /// it: the login saves too, before that view opens.
      /// </summary>
      string SourceProblem { get; }

      /// <summary>
      /// Hands <paramref name="source"/> to the session as soon as
      /// <paramref name="database"/> is opened (before login): once the
      /// database closed and released its file, the working copy is written
      /// back, then <paramref name="source"/> is disposed. A working copy is also
      /// written back after each save.
      /// </summary>
      void TrackVaultSource(IDatabase database, IVaultSource source);

      /// <summary>
      /// Registers <paramref name="database"/> as the current session. Any existing
      /// session is closed first (through the same write-back path).
      /// </summary>
      void StartSession(IDatabase database);

      /// <summary>
      /// Closes the current session, if any. Safe to call twice and from any thread.
      /// </summary>
      /// <param name="closeDatabase">
      /// When <see langword="true"/> (default), calls <see cref="IDatabase.Close"/> on the
      /// active database. Pass <see langword="false"/> when the database has already
      /// closed itself (e.g. from a <c>DatabaseClosed</c> handler) so the session is
      /// only cleared.
      /// </param>
      void EndSession(bool closeDatabase = true);

      /// <summary>
      /// Waits for pending write-backs, the last one of a session that just ended
      /// included. Returns <see langword="false"/> when <paramref name="timeout"/>
      /// elapsed first. Call before exit or when the host is about to suspend the
      /// process. A write-back that fails is reported, not thrown from here.
      /// </summary>
      Task<bool> FlushWriteBacksAsync(TimeSpan timeout);

      /// <summary>
      /// Runs <paramref name="operation"/> after every queued write-back, rename
      /// or delete. Checkouts go through here: the session that just ended may still
      /// be writing the vault that is opened again.
      /// An operation that waited for another one would wait for itself.
      /// </summary>
      Task<T> RunSourceOperationAsync<T>(Func<Task<T>> operation);

      /// <summary>
      /// Writes pending Core changes to the working copy, then writes it back to
      /// the durable source while the session stays open (e.g. when the app is
      /// backgrounded). Runs in order with close write-backs. <c>null</c> when
      /// no tracked database is open, or no longer is when its turn comes: the
      /// end of the session writes the last state.
      /// </summary>
      Task<VaultWriteBackResult?> FlushToSourceAsync();

      /// <summary>
      /// Deletes <paramref name="database"/>, the vault the user confirmed: Core deletes the
      /// working copy and closes, then the durable source is deleted instead of written back.
      /// Completes with what became of the durable vault once the source finished:
      /// <see cref="VaultDeleteResult.SessionEnded"/>, and nothing is deleted, once another vault
      /// is open or none is. Throws what <see cref="IDatabase.Delete"/> throws when Core cannot
      /// delete its file: the session then goes on.
      /// </summary>
      Task<VaultDeleteResult> DeleteVaultAsync(IDatabase database);

      /// <summary>
      /// Saves a vault whose username changed, then gives the durable vault its new name
      /// once its session ended, however it ends: an auto-logout can follow the save at once.
      /// The vault keeps its name when the save or the write-back fails, or when another
      /// vault has the new one. Throws what <see cref="IDatabase.SaveAsync"/> throws.
      /// </summary>
      Task SaveThenRenameAtEndAsync(IDatabase database, VaultRename rename);

      /// <summary>
      /// Applies the UI language for the current session: the vault's own when
      /// logged in, otherwise (or when it has none) the Windows language.
      /// </summary>
      void ApplySessionLanguage();

      /// <summary>
      /// Applies the UI theme and accent color for the current session, in one
      /// repaint: the vault's own when logged in, otherwise (or when it has
      /// none) the Windows theme and the default accent.
      /// </summary>
      /// <param name="forceRefresh">Repaint and notify open windows even when nothing changed.</param>
      void ApplySessionAppearance(bool forceRefresh = false);
   }

   internal enum VaultDeleteResult
   {
      Deleted = 0,

      /// <summary>Left alone: it is not the version that was open.</summary>
      ChangedElsewhere = 1,

      /// <summary>The source refused.</summary>
      Failed = 2,

      /// <summary>
      /// The session ended by itself just before (auto-logout): nothing was deleted, and the
      /// vault was written back as after any session.
      /// </summary>
      SessionEnded = 3,

      /// <summary>The vault is gone, but not a temporary file that a save of it had left there.</summary>
      LeftoverKept = 4,
   }

   /// <summary>The new name of a vault whose username changed (<see cref="ISessionService.SaveThenRenameAtEndAsync"/>).</summary>
   internal sealed class VaultRename(string newFileName)
   {
      private readonly TaskCompletionSource<bool> _saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
      private readonly TaskCompletionSource<VaultRenameOutcome> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);

      public string NewFileName { get; } = newFileName;

      /// <summary>
      /// Completes once the session ended, and the vault has its new name or kept the old
      /// one. Only wait for it after a successful save.
      /// </summary>
      public Task<VaultRenameOutcome> Outcome => _outcome.Task;

      /// <summary>Whether the save succeeded. The end of the session waits for it.</summary>
      internal Task<bool> Saved => _saved.Task;

      internal void SetSaved(bool saved) => _saved.SetResult(saved);

      internal void SetOutcome(VaultRenameOutcome outcome) => _outcome.SetResult(outcome);
   }

   /// <param name="Renamed">The durable vault now has the requested name.</param>
   /// <param name="Location">Where the vault is after the operation, as a text to show; <c>null</c> when unknown.</param>
   internal sealed record VaultRenameOutcome(bool Renamed, VaultWriteBackResult WriteBack, string? Location);

   /// <summary>When a write to the durable vault took place, in the life of its session.</summary>
   internal enum VaultWriteBackStage
   {
      /// <summary>The vault is open: a later write can still succeed.</summary>
      Open = 0,

      /// <summary>The last write of the session.</summary>
      Last = 1,

      /// <summary>The vault was to be deleted.</summary>
      Deletion = 2,
   }

   internal sealed class VaultWriteBackEventArgs(VaultWriteBackResult result, string message, VaultWriteBackStage stage) : EventArgs
   {
      public VaultWriteBackResult Result { get; } = result;

      /// <summary>Localized, path-free status text. Empty when there is nothing to say.</summary>
      public string Message { get; } = message;

      public VaultWriteBackStage Stage { get; } = stage;
   }
}
