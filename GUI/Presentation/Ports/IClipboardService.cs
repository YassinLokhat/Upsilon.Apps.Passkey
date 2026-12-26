using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// The app's clipboard. Extends Core's <see cref="IClipboardManager"/> with the
   /// clear a copy waits for. Copied values are marked as sensitive where the
   /// platform allows it. Callable from any thread.
   /// </summary>
   internal interface IClipboardService : IClipboardManager
   {
      /// <summary>
      /// Raised after a value was copied with an auto-clear delay, so the
      /// session can remember it for the clipboard-history scrub. Handlers must
      /// never log the value.
      /// </summary>
      event EventHandler<ClipboardSecretCopiedEventArgs>? SecretCopied;

      /// <summary>
      /// The copy that waits for its auto-clear, or <see langword="null"/> when none
      /// does. Drives the "Clears in N s" strip.
      /// </summary>
      PendingClipboardClear? PendingClear { get; }

      /// <summary>Raised on the UI thread when <see cref="PendingClear"/> changes.</summary>
      event EventHandler? PendingClearChanged;

      /// <summary>
      /// Same as <see cref="IClipboardManager.SetText(string, int)"/>, and tells whether
      /// the clipboard holds the text: what is cut may leave its field only then.
      /// </summary>
      /// <returns>
      /// False when the text is empty, or refused by the system, for example because
      /// another program holds the clipboard.
      /// </returns>
      bool TrySetText(string text, int autoClearAfter);

      /// <summary>
      /// Clears the copy that waits for its auto-clear now, if the clipboard still
      /// holds it. Tries once: when the system refuses, the copy goes on waiting and
      /// the clear is tried again on its own, a few seconds later at first. Right after
      /// such a refusal, only starts these waits over, so that asking several times in a
      /// row costs one try.
      /// </summary>
      void ClearIfStillOwned();

      /// <summary>
      /// Clears the copy that waits for its auto-clear if its delay has passed, by either
      /// clock, or if a clear was already refused. For a host that has just got the focus
      /// back: its timers may have slept, and the system may refuse a clear without the
      /// focus. So it tries at once, even right after a refusal.
      /// </summary>
      void ClearIfDue();

      /// <summary>
      /// Like <see cref="ClearIfStillOwned"/>, but for the last time: the app ends and
      /// nothing tries again after it. So it also tries right after a refusal.
      /// </summary>
      void ClearBeforeExit();
   }

   /// <summary>A copy that waits for its auto-clear.</summary>
   /// <param name="DueUtc">When the clear is, or was, due: a newer copy has its own.</param>
   /// <param name="IsBlocked">
   /// The system refused the clear, for example because another program holds the
   /// clipboard. The copy may still be there, and the clear is tried again until it is
   /// gone.
   /// </param>
   internal sealed record PendingClipboardClear(DateTimeOffset DueUtc, bool IsBlocked);

   internal sealed class ClipboardSecretCopiedEventArgs(string text) : EventArgs
   {
      public string Text { get; } = text;
   }
}
