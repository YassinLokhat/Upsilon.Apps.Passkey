namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// Host vault file access. On Windows this is the vault's own path; on Android,
   /// a private working copy of a vault kept in a folder of the user, with conflict
   /// detection. Owned by the session: disposed after the final write-back, which
   /// removes the working copy once it reached the durable source.
   /// </summary>
   internal interface IVaultSource : IAsyncDisposable
   {
      /// <summary>
      /// Local filesystem path Core can open (working copy or real file). For a
      /// working copy, only once <see cref="CheckoutAsync"/> succeeded.
      /// </summary>
      string WorkingPath { get; }

      /// <summary>The vault's file name, as it can be shown (may differ from <see cref="WorkingPath"/>'s).</summary>
      string DisplayName { get; }

      /// <summary>
      /// Where the vault is, as a text to show: its path, or "folder / file". It does
      /// not reopen the vault. Changes after <see cref="RenameAsync"/>.
      /// </summary>
      string Location { get; }

      /// <summary>
      /// The durable vault is elsewhere: it lacks every save until the next
      /// <see cref="WriteBackAsync"/>.
      /// </summary>
      bool IsWorkingCopy { get; }

      /// <summary>
      /// End of the name of the last conflict copy this source made, which is what the
      /// user can recognize it by; <c>null</c> when it made none. After
      /// <see cref="DeleteAsync"/>, only one made by it, which holds the version that was open.
      /// </summary>
      string? ConflictLabel { get; }

      /// <summary>
      /// End of the name of the conflict copy that holds someone else's version, changed while
      /// this source was writing the vault. Once per copy, for whoever tells the user:
      /// <c>null</c> when there is nothing new.
      /// </summary>
      string? TakeOtherLabel();

      /// <summary>
      /// Check out the working copy from the durable source. A working copy left by an
      /// interrupted run is first written back when the source did not change since,
      /// and set aside as a conflict copy otherwise.
      /// </summary>
      Task<VaultCheckoutResult> CheckoutAsync(CancellationToken cancellationToken = default);

      /// <summary>
      /// Write the working copy back to the durable source. Safe while Core
      /// still has the vault open (call <c>IDatabase.FlushPendingChanges</c>
      /// first). Returns a conflict result when the source changed since checkout, or no
      /// longer has what an earlier call wrote: the working copy then goes on in a file of
      /// its own, and the next call writes there.
      /// </summary>
      Task<VaultWriteBackResult> WriteBackAsync(CancellationToken cancellationToken = default);

      /// <summary>
      /// Deletes the durable vault. Only once Core deleted the working copy. Refuses
      /// (returns <c>false</c>) when the source changed since checkout.
      /// </summary>
      Task<bool> DeleteAsync(CancellationToken cancellationToken = default);

      /// <summary>
      /// Renames the durable vault once the database is closed and written back.
      /// Never overwrites an existing vault; returns <c>false</c> when the
      /// rename is refused or unsupported, or when the source is another version by
      /// now, leaving the vault under its old name.
      /// </summary>
      Task<bool> RenameAsync(string newFileName, CancellationToken cancellationToken = default);
   }

   internal enum VaultCheckoutResult
   {
      Fresh = 0,

      /// <summary>Unsaved changes from an interrupted run were written to the durable vault, which was then opened.</summary>
      RecoveredLocalChanges = 1,

      /// <summary>An interrupted run's changes conflicted with the source and were set aside.</summary>
      StaleCopyKeptAsConflict = 2,

      /// <summary>
      /// The working copy of an interrupted run was damaged: its changes that were nowhere
      /// else are lost. What was already sent may be in a conflict copy.
      /// </summary>
      LocalChangesLost = 3,
   }

   internal enum VaultWriteBackResult
   {
      Written = 0,

      /// <summary>Changed on both sides: the durable vault was left alone, and the working copy put next to it.</summary>
      Conflict = 1,

      /// <summary>Nothing to write.</summary>
      Skipped = 2,

      /// <summary>The working copy was kept.</summary>
      Failed = 3,

      /// <summary>
      /// The durable file is not a complete vault: it was left alone, and the working copy
      /// put next to it.
      /// </summary>
      SourceDamaged = 4,

      /// <summary>The durable vault had disappeared: it was put back.</summary>
      Restored = 5,

      /// <summary>The durable vault has disappeared, and nothing was changed since: it was not put back.</summary>
      SourceMissing = 6,

      /// <summary>
      /// The durable vault was changed elsewhere after the last save of the session, and from
      /// it as far as it tells: it was left alone.
      /// </summary>
      SourceChanged = 7,

      /// <summary>The working copy was damaged: the changes that were only there are lost.</summary>
      WorkingCopyDamaged = 8,
   }

   /// <summary>
   /// Finds and opens the vaults of a folder. <see cref="OpenAsync"/> and
   /// <see cref="CreateAsync"/> only build the source: the vault is not read before
   /// <see cref="IVaultSource.CheckoutAsync"/>.
   /// </summary>
   internal interface IVaultSourceFactory
   {
      /// <summary>
      /// Address of a file of a folder, for the other members. Opaque: never shown,
      /// logged nor split.
      /// </summary>
      string Locate(string folder, string fileName);

      /// <summary>The folder as the user knows it, as it can be shown.</summary>
      Task<string> GetFolderLabelAsync(string folder, CancellationToken cancellationToken = default);

      Task<bool> ExistsAsync(string location, CancellationToken cancellationToken = default);

      /// <summary>Open an existing vault.</summary>
      Task<IVaultSource> OpenAsync(string location, CancellationToken cancellationToken = default);

      /// <summary>
      /// Create a new vault. Nothing appears at <paramref name="location"/> until Core
      /// has created it.
      /// </summary>
      Task<IVaultSource> CreateAsync(string location, CancellationToken cancellationToken = default);
   }
}
