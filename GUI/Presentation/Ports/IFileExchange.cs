namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// A user-picked document for import or export. <see cref="Extension"/> keeps its leading dot
   /// and original casing (".json", ".CSV") and decides the plaintext format.
   /// </summary>
   internal sealed class ExchangeFile : IAsyncDisposable, IDisposable
   {
      /// <summary>Wraps a stream the host already opened; the file takes ownership of it.</summary>
      public ExchangeFile(Stream stream, string extension, string displayName)
      {
         Stream = stream ?? throw new ArgumentNullException(nameof(stream));
         Extension = extension ?? string.Empty;
         DisplayName = displayName ?? string.Empty;
      }

      /// <summary>Opens <paramref name="path"/>; the file owns the resulting stream.</summary>
      public ExchangeFile(string path, FileMode mode, FileAccess access, FileShare share)
      {
         Extension = Path.GetExtension(path);
         DisplayName = Path.GetFileName(path);
         Stream = new FileStream(path, mode, access, share);
      }

      public Stream Stream { get; }

      public string Extension { get; }

      public string DisplayName { get; }

      public ValueTask DisposeAsync() => Stream.DisposeAsync();

      public void Dispose() => Stream.Dispose();
   }

   /// <summary>
   /// Stream-based file picking so hosts without file-system paths (Android SAF) can
   /// import and export without staging plaintext in temporary files.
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
