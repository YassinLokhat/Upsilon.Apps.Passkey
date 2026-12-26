namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>
   /// Where a working copy comes from: written next to it, it is all that remains when the
   /// system kills the app. A later version may add members, not change these.
   /// </summary>
   /// <param name="Folder">Address of the user's folder. Never shown nor logged.</param>
   /// <param name="FolderName">The folder as the user knows it.</param>
   /// <param name="FileName">The vault's file in that folder: a conflict copy after a conflict.</param>
   /// <param name="LocalName">The file Core opened, named after the vault at that time. Never renamed.</param>
   /// <param name="Base">
   /// The folder's version when it was last read or written; <c>null</c> for a vault never
   /// written there. Its <see cref="VaultFingerprint.Edits"/> are empty once nothing of the vault
   /// is left there: the folder then lacks all of it.
   /// </param>
   /// <param name="Sending">The write in progress, <c>null</c> between two writes.</param>
   /// <param name="Proof">
   /// A line of the activity log (<see cref="VaultLog"/>) that every version made from the one
   /// this session put in the folder has. Without it there, the folder no longer holds what
   /// the session saved. <c>null</c> as long as the session has put nothing there but lines of
   /// that log; empty when no line can prove it.
   /// </param>
   /// <param name="NewName">The name the file is being given, noted before it is; else <c>null</c>.</param>
   /// <param name="SetAside">
   /// The last conflict copy that holds someone else's version: they changed the vault while it
   /// was being written. Noted before the file gets that name, then kept as long as the record,
   /// so that it is told even after the app was stopped; <c>null</c> when there is none.
   /// </param>
   internal sealed record VaultRecord(
      string Folder,
      string FolderName,
      string FileName,
      string LocalName,
      VaultFingerprint? Base = null,
      VaultSending? Sending = null,
      string? Proof = null,
      string? NewName = null,
      string? SetAside = null)
   {
      /// <summary>
      /// Whether <paramref name="mine"/> holds something the folder lacked when it was last read
      /// or written: a change made since, or all of it when it was being put there as a new file.
      /// </summary>
      public bool IsAhead(VaultFingerprint mine)
      {
         ArgumentNullException.ThrowIfNull(mine);

         return Base?.Edits != mine.Edits
            || Sending is { Previous: null };
      }
   }

   /// <summary>
   /// A write to the folder, noted before its first step: whatever stops it, what the folder
   /// then holds tells whether to finish it or to undo it.
   /// </summary>
   /// <param name="New">The version being written.</param>
   /// <param name="Target">The name it will have.</param>
   /// <param name="Part">The name it is written under.</param>
   /// <param name="Proof">A version that has this line has all the data of <paramref name="New"/>. Becomes <see cref="VaultRecord.Proof"/>.</param>
   /// <param name="Previous">The name the replaced version waits under; <c>null</c> when nothing is replaced.</param>
   /// <param name="Replaced">Content of the version being replaced. Not always <see cref="VaultRecord.Base"/>: it may have a longer activity log.</param>
   internal sealed record VaultSending(
      VaultFingerprint New,
      string Target,
      string Part,
      string Proof,
      string? Previous = null,
      string? Replaced = null);
}
