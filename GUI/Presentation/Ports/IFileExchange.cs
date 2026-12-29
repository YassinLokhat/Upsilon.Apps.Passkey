namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// A user-picked document for import or export. <see cref="Extension"/> keeps its leading dot
   /// and original casing (".json", ".CSV") and decides the plaintext format.
   /// </summary>
   internal sealed class ExchangeFile : IAsyncDisposable, IDisposable
   {
      private readonly Func<bool>? _discard;

      /// <summary>Wraps a stream the host already opened; the file takes ownership of it.</summary>
      /// <param name="discard">Deletes the document (<see cref="TryDiscard"/>); never throws.</param>
      public ExchangeFile(Stream stream, string extension, string fileName, Func<bool>? discard = null)
      {
         Stream = stream ?? throw new ArgumentNullException(nameof(stream));
         Extension = extension ?? string.Empty;
         FileName = fileName ?? string.Empty;
         _discard = discard;
      }

      /// <summary>Opens <paramref name="path"/>; the file owns the resulting stream.</summary>
      /// <param name="discard">Deletes the document (<see cref="TryDiscard"/>); never throws.</param>
      public ExchangeFile(string path, FileMode mode, FileAccess access, FileShare share, Func<bool>? discard = null)
      {
         Extension = Path.GetExtension(path);
         FileName = Path.GetFileName(path);
         Stream = new FileStream(path, mode, access, share);
         _discard = discard;
      }

      public Stream Stream { get; }

      public string Extension { get; }

      /// <summary>Its name, which somebody else may have chosen: <see cref="Localization.NameText"/> shows it.</summary>
      public string FileName { get; }

      /// <summary>
      /// Deletes a document that was written in part, or is no longer wanted: an export is in
      /// clear. Call it once the file is disposed, on a worker thread: a provider can be slow.
      /// </summary>
      /// <returns><c>false</c> when something may be left of it.</returns>
      public bool TryDiscard() => _discard?.Invoke() ?? false;

      public ValueTask DisposeAsync() => Stream.DisposeAsync();

      public void Dispose() => Stream.Dispose();
   }

   /// <summary>
   /// Stream-based file picking so hosts without file-system paths (Android SAF) can
   /// import and export without staging plaintext in temporary files. What fails, opening a
   /// document or using its stream, is an <see cref="IOException"/>, an
   /// <see cref="UnauthorizedAccessException"/>, a <see cref="NotSupportedException"/> or an
   /// <see cref="InvalidOperationException"/>: any other would end an Android app.
   /// </summary>
   internal interface IFileExchange
   {
      /// <summary>Returns <see langword="null"/> when the user cancels.</summary>
      Task<ExchangeFile?> OpenReadAsync(string title, IReadOnlyList<string> extensions, CancellationToken cancellationToken = default);

      /// <summary>
      /// Returns a writable, empty stream, or <see langword="null"/> when the user cancels
      /// or declines to replace an existing document.
      /// </summary>
      Task<ExchangeFile?> OpenWriteAsync(string title, string suggestedFileName, string extension, CancellationToken cancellationToken = default);
   }
}
