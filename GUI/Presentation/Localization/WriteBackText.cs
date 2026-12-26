using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Localization
{
   /// <summary>What to tell the user about a write to the durable vault.</summary>
   internal static class WriteBackText
   {
      /// <summary>The message for a write that is over.</summary>
      /// <param name="conflictLabel">End of the conflict copy's name (<see cref="IVaultSource.ConflictLabel"/>), when one was made.</param>
      /// <param name="failure">What made the write fail, if known.</param>
      /// <returns>Empty when there is nothing to say: the vault was written, or did not have to be.</returns>
      public static string Describe(VaultWriteBackResult result, string? conflictLabel = null, Exception? failure = null) => result switch
      {
         VaultWriteBackResult.Conflict => Strings.Format(nameof(Strings.Login_WriteBackConflict), conflictLabel),
         VaultWriteBackResult.SourceDamaged => Strings.Format(nameof(Strings.Login_WriteBackSourceDamaged), conflictLabel),
         VaultWriteBackResult.Restored => Strings.Login_WriteBackRestored,
         VaultWriteBackResult.SourceMissing => Strings.Login_WriteBackSourceMissing,
         VaultWriteBackResult.SourceChanged => Strings.Login_WriteBackSourceChanged,
         VaultWriteBackResult.WorkingCopyDamaged when conflictLabel is not null =>
            Strings.Format(nameof(Strings.Login_WorkingCopyDamagedWithConflict), conflictLabel),
         VaultWriteBackResult.WorkingCopyDamaged => Strings.Login_WorkingCopyDamaged,
         VaultWriteBackResult.Failed when failure is null => Strings.Login_WriteBackFailed,
         VaultWriteBackResult.Failed => Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), ErrorText.Describe(failure)),
         _ => string.Empty,
      };
   }
}
