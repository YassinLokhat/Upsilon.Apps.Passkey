using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>A system that hands over the documents the user picks, without a path, as Android does.</summary>
   internal sealed class FakePickedFiles : IFileExchange
   {
      /// <summary>Gives the document to import, or <c>null</c> when the user gives up.</summary>
      public Func<ExchangeFile?> Reading { get; set; } = static () => null;

      /// <summary>Gives the document to export to, or <c>null</c> when the user gives up.</summary>
      public Func<ExchangeFile?> Writing { get; set; } = static () => null;

      public Task<ExchangeFile?> OpenReadAsync(string title, IReadOnlyList<string> extensions, CancellationToken cancellationToken = default)
         => Task.FromResult(Reading());

      public Task<ExchangeFile?> OpenWriteAsync(string title, string suggestedFileName, string extension, CancellationToken cancellationToken = default)
         => Task.FromResult(Writing());
   }

   /// <summary>A document in the hands of another app, which can fail at any step.</summary>
   internal sealed class FakeDocument(params byte[] content) : Stream
   {
      private readonly MemoryStream _content = new(content, writable: false);
      private readonly MemoryStream _written = new();

      /// <summary>What was written to it.</summary>
      public byte[] Written => _written.ToArray();

      public bool IsClosed { get; private set; }

      /// <summary>Runs before each read.</summary>
      public Action? Reading { get; set; }

      /// <summary>Runs before each write.</summary>
      public Action? Writing { get; set; }

      /// <summary>The most bytes it takes: a longer write fails, once it wrote what fits.</summary>
      public int Room { get; set; } = int.MaxValue;

      /// <summary>Runs when it closes: some apps only fail then.</summary>
      public Action? Closing { get; set; }

      public override bool CanRead => true;

      public override bool CanSeek => false;

      public override bool CanWrite => true;

      public override long Length => throw new NotSupportedException();

      public override long Position
      {
         get => throw new NotSupportedException();
         set => throw new NotSupportedException();
      }

      public override void Flush()
      {
      }

      public override int Read(byte[] buffer, int offset, int count)
      {
         Reading?.Invoke();
         return _content.Read(buffer, offset, count);
      }

      public override void Write(byte[] buffer, int offset, int count)
      {
         Writing?.Invoke();
         int fits = (int)Math.Min(count, Room - _written.Length);
         _written.Write(buffer, offset, fits);
         if (fits < count)
         {
            throw new IOException("full");
         }
      }

      public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

      public override void SetLength(long value) => throw new NotSupportedException();

      protected override void Dispose(bool disposing)
      {
         if (disposing && !IsClosed)
         {
            IsClosed = true;
            Closing?.Invoke();
         }

         base.Dispose(disposing);
      }
   }
}
