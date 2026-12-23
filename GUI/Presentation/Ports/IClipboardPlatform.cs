namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// The platform's clipboard, as the shared <see cref="Services.ClipboardService"/>
   /// uses it: when to clear a copy, and when to try again, is up to the service.
   /// </summary>
   internal interface IClipboardPlatform
   {
      /// <summary>
      /// Puts <paramref name="text"/> on the clipboard, marked as sensitive where the
      /// platform allows it (out of its history, cloud sync and previews). UI thread,
      /// synchronous, and without letting another copy in while it runs: one of the two
      /// would stay without its clear.
      /// </summary>
      /// <param name="text">The text to copy; never logged.</param>
      /// <param name="clearAfter">
      /// How long the copy may stay, for a platform that can also clear it once the app
      /// is gone; <see langword="null"/> means it is never cleared.
      /// </param>
      /// <returns>
      /// What names this copy for <see cref="TryClear"/>, without holding its text;
      /// <see langword="null"/> only when the clipboard is sure not to hold it. In
      /// doubt, the name, and no exception: without it, the copy is never cleared.
      /// </returns>
      object? Write(string text, TimeSpan? clearAfter);

      /// <summary>
      /// Clears the clipboard if it still holds <paramref name="copy"/>. UI thread, and
      /// synchronous: nothing can be awaited when the process ends.
      /// </summary>
      /// <param name="copy">What <see cref="Write"/> returned.</param>
      /// <returns>
      /// <see langword="true"/> only when the copy is sure to be gone: cleared here, or
      /// already replaced by something else, which is left alone.
      /// <see langword="false"/> while it may still be there: another program holds the
      /// clipboard, or its content can be neither read nor told apart from the copy. That
      /// includes a clipboard that only looks empty, as Android shows it to an app
      /// without the focus. A refusal is not thrown.
      /// </returns>
      bool TryClear(object copy);

      /// <summary>
      /// Removes <paramref name="texts"/> from the platform's clipboard history, where
      /// it has one. Any thread.
      /// </summary>
      /// <returns>The number of entries removed.</returns>
      Task<int> RemoveFromHistoryAsync(IReadOnlySet<string> texts, CancellationToken cancellationToken);
   }
}
