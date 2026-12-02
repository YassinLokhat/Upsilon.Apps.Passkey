using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Conflict copies listed on the login screen and saved through the host file exchange.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class LoginConflictCopiesTests
   {
      private FakeDialogService _dialogs = null!;

      [TestInitialize]
      public void Initialize()
      {
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         AppServices.Reset();
         _dialogs = new FakeDialogService();
         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Dialogs = _dialogs;
         AppServices.Paths = new FakeAppPaths(UnitTestsHelper.ComputeTestDirectory());
         AppServices.VaultSources = new PathVaultSourceFactory();
         AppServices.Clipboard = new FakeClipboardService();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
      }

      [TestCleanup]
      public void Cleanup() => AppServices.Reset();

      [TestMethod]
      public async Task Case01_WithoutStoreOrFiles_NothingIsListedOrSaved()
      {
         LoginViewModel vm = new();
         vm.RefreshConflictCopies();

         _ = vm.HasConflictCopies.Should().BeFalse();
         _ = vm.ConflictCopiesMessage.Should().BeEmpty();

         await vm.SaveConflictCopiesAsync();
         _ = vm.IsBusy.Should().BeFalse();
      }

      [TestMethod]
      public async Task Case02_EveryCopyIsWrittenThenDeleted()
      {
         MemoryConflictCopyStore store = new("a.pku", "b.pku");
         RecordingFileExchange files = new();
         AppServices.ConflictCopies = store;
         AppServices.Files = files;

         LoginViewModel vm = new();
         vm.RefreshConflictCopies();
         _ = vm.ConflictCopyCount.Should().Be(2);
         _ = vm.ConflictCopiesMessage.Should().Be(Strings.Format(nameof(Strings.Login_ConflictCopies), 2));

         await vm.SaveConflictCopiesAsync();

         _ = files.Written.Should().Equal("a.pku", "b.pku");
         _ = files.Contents.Should().Equal("content of a.pku", "content of b.pku");
         _ = store.List().Should().BeEmpty();
         _ = vm.HasConflictCopies.Should().BeFalse();
      }

      [TestMethod]
      public async Task Case03_CancelledPicker_KeepsTheRemainingCopies()
      {
         MemoryConflictCopyStore store = new("a.pku", "b.pku");
         AppServices.ConflictCopies = store;
         AppServices.Files = new RecordingFileExchange { CancelAfter = 1 };

         LoginViewModel vm = new();
         await vm.SaveConflictCopiesAsync();

         _ = store.List().Select(x => x.FileName).Should().Equal("b.pku");
         _ = vm.ConflictCopyCount.Should().Be(1);
      }

      [TestMethod]
      public async Task Case04_ReadFailure_WarnsAndStops()
      {
         MemoryConflictCopyStore store = new("a.pku", "b.pku") { FailReads = true };
         AppServices.ConflictCopies = store;
         AppServices.Files = new RecordingFileExchange();

         LoginViewModel vm = new();
         await vm.SaveConflictCopiesAsync();

         _ = _dialogs.Warnings.Should().ContainSingle().Which.Should().Be(Strings.Msg_ConflictCopySaveFailed);
         _ = store.List().Should().HaveCount(2);
         _ = vm.IsBusy.Should().BeFalse();
      }

      private sealed class MemoryConflictCopyStore(params string[] fileNames) : IConflictCopyStore
      {
         private readonly List<ConflictCopy> _copies = [.. fileNames.Select(x => new ConflictCopy(x, x, DateTime.UtcNow))];

         public bool FailReads { get; init; }

         public IReadOnlyList<ConflictCopy> List() => [.. _copies];

         public Stream OpenRead(ConflictCopy copy)
            => FailReads
               ? throw new IOException("unreadable")
               : new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"content of {copy.FileName}"));

         public void Delete(ConflictCopy copy) => _ = _copies.Remove(copy);
      }

      private sealed class RecordingFileExchange : IFileExchange
      {
         public int CancelAfter { get; init; } = int.MaxValue;

         public List<string> Written { get; } = [];

         public List<string> Contents { get; } = [];

         public Task<ExchangeFile?> OpenReadAsync(string title, IReadOnlyList<string> extensions, CancellationToken cancellationToken = default)
            => Task.FromResult<ExchangeFile?>(null);

         public Task<ExchangeFile?> OpenWriteAsync(string title, string suggestedFileName, string extension, CancellationToken cancellationToken = default)
         {
            if (Written.Count >= CancelAfter)
            {
               return Task.FromResult<ExchangeFile?>(null);
            }

            Written.Add(suggestedFileName);
            CapturingStream stream = new(text => Contents.Add(text));
            return Task.FromResult<ExchangeFile?>(new ExchangeFile(stream, extension, suggestedFileName));
         }
      }

      private sealed class CapturingStream(Action<string> onClose) : MemoryStream
      {
         private bool _closed;

         protected override void Dispose(bool disposing)
         {
            if (!_closed)
            {
               _closed = true;
               onClose(System.Text.Encoding.UTF8.GetString(ToArray()));
            }

            base.Dispose(disposing);
         }
      }
   }
}
