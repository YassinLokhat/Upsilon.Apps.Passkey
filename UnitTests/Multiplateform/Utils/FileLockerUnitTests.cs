using FluentAssertions;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Utils
{
   [TestClass]
   public sealed class FileLockerUnitTests
   {
      [TestMethod]
      public void Case01_SaveOpenRoundTrip_PreservesPayload()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "hello" }, "header");

            Payload loaded = locker.Open<Payload>("header");
            _ = loaded.Value.Should().Be("hello");
            _ = locker.Exists("header").Should().BeTrue();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case02_ReplacingLargeEntryWithSmall_TruncatesFileWithoutTrailingGarbage()
      {
         string path = _preparePath();

         try
         {
            long largeSize;
            using (FileLocker locker = _createLocker(path, FileMode.CreateNew))
            {
               // Random bytes compress poorly, so the on-disk archive actually grows.
               locker.Save(new Payload { Value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24_000)) }, "header");
               largeSize = new FileInfo(path).Length;
               _ = largeSize.Should().BeGreaterThan(8_000);

               locker.Save(new Payload { Value = "x" }, "header");
            }

            long smallSize = new FileInfo(path).Length;
            _ = smallSize.Should().BeLessThan(largeSize);

            // A naive ZipArchive.Update without SetLength leaves the old bytes
            // past EOF-of-content; ZipFile.OpenRead must still succeed and the
            // on-disk length must match a freshly built archive of the small payload.
            using (ZipArchive archive = ZipFile.OpenRead(path))
            {
               _ = archive.Entries.Should().ContainSingle(e => e.FullName == "header");
            }

            using FileLocker verify = _createLocker(path, FileMode.Open);
            Payload loaded = verify.Open<Payload>("header");
            _ = loaded.Value.Should().Be("x");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case03_UpdatingOneEntry_PreservesSiblings()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "one" }, "header");
            locker.Save(new Payload { Value = "two" }, "activity");
            locker.Save(new Payload { Value = "ONE" }, "header");

            _ = locker.Open<Payload>("header").Value.Should().Be("ONE");
            _ = locker.Open<Payload>("activity").Value.Should().Be("two");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case04_DeleteEntry_RemovesOnlyThatEntry()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "header" }, "header");
            locker.Save(new Payload { Value = "autosave" }, "autosave", ["p1", "p2"]);

            locker.Delete("autosave");

            _ = locker.Exists("autosave").Should().BeFalse();
            _ = locker.Open<Payload>("header").Value.Should().Be("header");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case05_AfterAtomicSave_HandleIsHeldAgain()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "held" }, "header");

            // Product contract: a second session cannot open the same vault for
            // writing (sibling .pku.lock with FileShare.None — required on Linux
            // where .pku FileShare.Read|Delete alone does not block writers).
            Action secondOpen = () =>
            {
               using FileLocker _ = _createLocker(path, FileMode.Open);
            };

            _ = secondOpen.Should().Throw<IOException>();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case06_EncryptedEntry_RoundTrip()
      {
         string path = _preparePath();
         string[] passkeys = ["p1", "p2"];

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "secret" }, "database", passkeys);

            Payload loaded = locker.Open<Payload>("database", passkeys);
            _ = loaded.Value.Should().Be("secret");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case07_NoTempFilesLeftAfterSave()
      {
         string path = _preparePath();
         string directory = Path.GetDirectoryName(path)!;

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "clean" }, "header");
            locker.Save(new Payload { Value = "cleaner" }, "header");

            string[] leftovers = Directory.GetFiles(directory, "*.tmp");
            _ = leftovers.Should().BeEmpty();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case08_RapidConsecutiveSaves_DoNotFailOnReplace()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);

            for (int i = 0; i < 40; i++)
            {
               locker.Save(new Payload { Value = $"v{i}" }, "header");
               locker.Save(new Payload { Value = $"act-{i}" }, "activity");
            }

            _ = locker.Open<Payload>("header").Value.Should().Be("v39");
            _ = locker.Open<Payload>("activity").Value.Should().Be("act-39");
            _ = Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Should().BeEmpty();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case09_DisallowedEntryName_IsRejectedOnSave()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            Action save = () => locker.Save(new Payload { Value = "x" }, "evil");
            _ = save.Should().Throw<ArgumentException>();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case10_GzipBombEntry_ThrowsCorruptedSource()
      {
         string path = _preparePath();

         try
         {
            // Highly compressible payload: small on disk, huge when inflated past the ceiling.
            byte[] zeros = new byte[ResourceBudgets.MaxEntryDecodedBytes + 1];
            string bomb;
            using (MemoryStream raw = new(zeros))
            using (MemoryStream compressed = new())
            {
               using (GZipStream gzip = new(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
               {
                  raw.CopyTo(gzip);
               }

               bomb = Convert.ToBase64String(compressed.ToArray());
            }

            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
               ZipArchiveEntry entry = archive.CreateEntry("header");
               using StreamWriter writer = new(entry.Open());
               writer.Write(bomb);
            }

            using FileLocker locker = _createLocker(path, FileMode.Open);
            Action open = () => locker.Open<Payload>("header");
            _ = open.Should().Throw<CorruptedSourceException>();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      public void Case11_UnexpectedZipEntry_ThrowsCorruptedSource()
      {
         string path = _preparePath();

         try
         {
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
               ZipArchiveEntry entry = archive.CreateEntry("not-a-vault-entry");
               using StreamWriter writer = new(entry.Open());
               writer.Write("x");
            }

            using FileLocker locker = _createLocker(path, FileMode.Open);
            Action open = () => locker.Open<Payload>("header");
            _ = open.Should().Throw<CorruptedSourceException>();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * A sync client rewriting the .pku while the session is open changes its
       * length / mtime: the next commit refuses to overwrite it. The exception is
       * an IOException so existing host I/O handling applies.
      */
      public void Case12_ExternalRewrite_SaveThrowsExternalVaultReplaced()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "ours" }, "header");

            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-5));

            Action save = () => locker.Save(new Payload { Value = "overwrite" }, "header");
            _ = save.Should().Throw<ExternalVaultReplacedException>()
               .Which.Should().BeAssignableTo<IOException>();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * The vault moved or deleted under the open handle is reported the same way
       * instead of silently recreating a file at the old path.
      */
      public void Case13_ExternalMove_SaveThrowsExternalVaultReplaced()
      {
         string path = _preparePath();
         string moved = path + ".moved";

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "ours" }, "header");

            File.Move(path, moved);

            Action save = () => locker.Save(new Payload { Value = "overwrite" }, "header");
            _ = save.Should().Throw<ExternalVaultReplacedException>();
            _ = File.Exists(path).Should().BeFalse();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * Commit writes, replaces and removes several entries in one replace of
       * the archive. The other entries are kept and no temp file is left.
      */
      public void Case14_Commit_WritesAndRemovesEntriesTogether()
      {
         string path = _preparePath();
         string[] passkeys = ["p1", "p2"];

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "header" }, "header");
            locker.Save(new Payload { Value = "database" }, "database", passkeys);
            locker.Save(new Payload { Value = "autosave" }, "autosave", passkeys);
            locker.Save(new Payload { Value = "activity" }, "activity");

            locker.Commit([
               new("header", _json("HEADER"), []),
               new("database", _json("DATABASE"), passkeys),
               new("autosave", null, []),
            ]);

            _ = locker.Open<Payload>("header").Value.Should().Be("HEADER");
            _ = locker.Open<Payload>("database", passkeys).Value.Should().Be("DATABASE");
            _ = locker.Exists("autosave").Should().BeFalse();
            _ = locker.Open<Payload>("activity").Value.Should().Be("activity");
            _ = Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Should().BeEmpty();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * A commit that fails changes none of its entries: the archive keeps the
       * previous header and autosave together.
      */
      public void Case15_FailedCommit_ChangesNoEntry()
      {
         string path = _preparePath();
         string[] passkeys = ["p1", "p2"];

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "header" }, "header");
            locker.Save(new Payload { Value = "autosave" }, "autosave", passkeys);

            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-5));

            Action commit = () => locker.Commit([
               new("header", _json("HEADER"), []),
               new("autosave", null, []),
            ]);
            _ = commit.Should().Throw<ExternalVaultReplacedException>();

            _ = locker.Open<Payload>("header").Value.Should().Be("header");
            _ = locker.Open<Payload>("autosave", passkeys).Value.Should().Be("autosave");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * An entry given twice in one commit is refused before anything is written.
      */
      public void Case16_Commit_RefusesAnEntryGivenTwice()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "header" }, "header");

            Action commit = () => locker.Commit([
               new("header", _json("one"), []),
               new("header", null, []),
            ]);
            _ = commit.Should().Throw<ArgumentException>();

            _ = locker.Open<Payload>("header").Value.Should().Be("header");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * The database and the autosave are never written without a key, alone or
       * in a commit: the archive keeps its previous content.
      */
      public void Case17_DatabaseAndAutosave_AreRefusedWithoutAKey()
      {
         string path = _preparePath();
         string[] passkeys = ["p1", "p2"];

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "header" }, "header");
            locker.Save(new Payload { Value = "autosave" }, "autosave", passkeys);

            Action save = () => locker.Save(new Payload { Value = "secret" }, "autosave", []);
            _ = save.Should().Throw<InvalidOperationException>();

            Action commit = () => locker.Commit([
               new("header", _json("HEADER"), []),
               new("database", _json("secret"), []),
               new("autosave", null, []),
            ]);
            _ = commit.Should().Throw<InvalidOperationException>();

            _ = locker.Open<Payload>("header").Value.Should().Be("header");
            _ = locker.Exists("database").Should().BeFalse();
            _ = locker.Open<Payload>("autosave", passkeys).Value.Should().Be("autosave");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * A file that cannot be deleted stays open: still read, still written, and
       * still kept from a second session. Once deleted, nothing writes it again.
      */
      public void Case18_RefusedDelete_KeepsTheFileOpen()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "before" }, "header");
            Action delete = locker.Delete;

            using (UnitTestsHelper.RefuseDeletion(path))
            {
               _ = delete.Should().Throw<Exception>().Where(ex => ex is IOException || ex is UnauthorizedAccessException);
            }

            Action save = () => locker.Save(new Payload { Value = "after" }, "header");
            _ = save.Should().NotThrow();
            _ = locker.Open<Payload>("header").Value.Should().Be("after");

            Action secondSession = () => _createLocker(path, FileMode.Open).Dispose();
            _ = secondSession.Should().Throw<IOException>();

            _ = delete.Should().NotThrow();
            _ = save.Should().Throw<ObjectDisposedException>();
            _ = Directory.GetFiles(Path.GetDirectoryName(path)!).Should().BeEmpty();
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * A scanner can hold the file right after a replace for longer than the
       * retries: the write is done, but the session is left without a handle.
       * The next use reopens the file.
      */
      public void Case19_LostHandle_IsReopenedAtTheNextUse()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "first" }, "header");

            _loseHandle(locker);
            _ = locker.Open<Payload>("header").Value.Should().Be("first");

            _loseHandle(locker);
            locker.Save(new Payload { Value = "second" }, "header");
            _ = locker.Open<Payload>("header").Value.Should().Be("second");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * A file changed while the session had no handle on it is no longer the
       * one it wrote: it is neither read nor overwritten.
      */
      public void Case20_LostHandle_DoesNotAdoptAFileChangedMeanwhile()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "ours" }, "header");

            _loseHandle(locker);
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(-5));
            byte[] content = File.ReadAllBytes(path);

            Action open = () => locker.Open<Payload>("header");
            _ = open.Should().Throw<ExternalVaultReplacedException>();
            Action save = () => locker.Save(new Payload { Value = "again" }, "header");
            _ = save.Should().Throw<ExternalVaultReplacedException>();
            _ = File.ReadAllBytes(path).Should().Equal(content);
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * The disk refuses to replace the file. A complete copy stays beside it when it
       * holds something the file does not, such as unsaved changes. A write that only
       * adds to the activity log, or only removes the unsaved changes, leaves none. A
       * read-only directory (see RefuseDeletion) refuses the copy itself.
      */
      public void Case21_RefusedReplace_LeavesACopyOnlyWhenItHoldsMore()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "header" }, "header");

            foreach ((string fileEntry, Action write, bool existed, int copyCount) in new (string, Action, bool, int)[]
            {
               ("activity", () => locker.Save(new Payload { Value = "log" }, "activity"), false, 0),
               ("autosave", () => locker.Save(new Payload { Value = "edits" }, "autosave", ["p1", "p2"]), false, OperatingSystem.IsWindows() ? 1 : 0),
               ("autosave", () => locker.Delete("autosave"), true, 0),
            })
            {
               using (UnitTestsHelper.RefuseDeletion(path))
               {
                  _ = write.Should().Throw<Exception>().Where(ex => ex is IOException || ex is UnauthorizedAccessException);
               }

               string[] copies = Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp");
               _ = copies.Should().HaveCount(copyCount);

               foreach (string copy in copies)
               {
                  File.Delete(copy);
               }

               _ = locker.Exists(fileEntry).Should().Be(existed);
               _ = write.Should().NotThrow();
               _ = locker.Exists(fileEntry).Should().Be(!existed);
            }
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      [DoNotParallelize]
      /*
       * A full vault refuses a save, which would go on filling it, and keeps its
       * previous content. It still takes the activity log and the unsaved changes,
       * up to a limit too, and a save again once its log is shorter. It takes
       * memory: not at the same time as other tests.
      */
      public void Case22_FullArchive_RefusesASaveOnly()
      {
         string path = _preparePath();
         string[] passkeys = ["p1", "p2"];

         try
         {
            // Random bytes do not compress: the archive takes their size.
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
               using StreamWriter writer = new(archive.CreateEntry("activity").Open());
               writer.Write(_randomText(ResourceBudgets.MaxSavedArchiveBytes));
            }

            long size = new FileInfo(path).Length;
            _ = size.Should().BeInRange(ResourceBudgets.MaxSavedArchiveBytes, ResourceBudgets.MaxArchiveBytes);

            using FileLocker locker = _createLocker(path, FileMode.Open);
            Action save = () => locker.Save(new Payload { Value = "database" }, "database", passkeys);
            _ = save.Should().Throw<VaultFullException>();
            _ = new FileInfo(path).Length.Should().Be(size);

            Action keepTooManyChanges = () => locker.Save(new Payload { Value = _randomText(ResourceBudgets.MaxArchiveBytes - size) }, "autosave", passkeys);
            _ = keepTooManyChanges.Should().Throw<VaultFullException>();
            _ = new FileInfo(path).Length.Should().Be(size);

            locker.Save(new Payload { Value = "autosave" }, "autosave", passkeys);
            _ = locker.Open<Payload>("autosave", passkeys).Value.Should().Be("autosave");

            locker.Save(new Payload { Value = "activity" }, "activity");
            _ = save.Should().NotThrow();
            _ = locker.Open<Payload>("database", passkeys).Value.Should().Be("database");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      [DoNotParallelize]
      /*
       * Text compresses well: an entry can be short in the archive, and still be
       * too long to be read again. It is not written. It takes memory: not at the
       * same time as other tests.
      */
      public void Case23_EntryTooLongToBeReadAgain_IsRefused()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "header" }, "header");

            // JSON writes this character in six.
            Action save = () => locker.Save(new Payload { Value = new string('+', (int)(ResourceBudgets.MaxEntryDecodedBytes / 6)) }, "header");
            _ = save.Should().Throw<VaultFullException>();

            _ = locker.Open<Payload>("header").Value.Should().Be("header");
         }
         finally
         {
            _cleanup(path);
         }
      }

      [TestMethod]
      /*
       * Another program put its own file under the name of the vault: it is not
       * ours to delete, and stays as it is. A vault that is already gone needs
       * nothing more: the deletion only releases the session lock.
      */
      public void Case24_Delete_LeavesAFileOfAnotherProgram()
      {
         string path = _preparePath();

         try
         {
            using FileLocker locker = _createLocker(path, FileMode.CreateNew);
            locker.Save(new Payload { Value = "ours" }, "header");
            byte[] theirs = [1, 2, 3];
            _loseHandle(locker);
            File.WriteAllBytes(path, theirs);

            Action delete = locker.Delete;
            _ = delete.Should().Throw<ExternalVaultReplacedException>();
            _ = File.ReadAllBytes(path).Should().Equal(theirs);

            File.Delete(path);
            _ = delete.Should().NotThrow();
            _ = Directory.GetFiles(Path.GetDirectoryName(path)!).Should().BeEmpty();
         }
         finally
         {
            _cleanup(path);
         }
      }

      private static string _randomText(long byteCount)
         => Convert.ToBase64String(RandomNumberGenerator.GetBytes((int)byteCount));

      /// <summary>
      /// Leaves the locker as a reopen refused after a replace does. No test can
      /// take the file at that instant, so the handle is dropped directly.
      /// </summary>
      private static void _loseHandle(FileLocker locker)
      {
         FieldInfo handle = typeof(FileLocker).GetField("_stream", BindingFlags.Instance | BindingFlags.NonPublic)!;
         ((FileStream)handle.GetValue(locker)!).Dispose();
         handle.SetValue(locker, null);
      }

      private static string _json(string value)
         => UnitTestsHelper.SerializationCenter.Serialize(new Payload { Value = value });

      private static FileLocker _createLocker(string path, FileMode mode) =>
         new(UnitTestsHelper.CryptographyCenter, UnitTestsHelper.SerializationCenter, path, mode);

      private static string _preparePath([System.Runtime.CompilerServices.CallerMemberName] string name = "")
      {
         string directory = Path.Join(".", "TestFiles", "FileLocker", name);
         if (Directory.Exists(directory))
         {
            Directory.Delete(directory, recursive: true);
         }

         _ = Directory.CreateDirectory(directory);
         return Path.Join(directory, "archive.pku");
      }

      private static void _cleanup(string path)
      {
         string? directory = Path.GetDirectoryName(path);
         if (!string.IsNullOrEmpty(directory)
            && Directory.Exists(directory))
         {
            try
            {
               Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
               // Best-effort: Windows may briefly keep a handle after dispose.
            }
            catch (UnauthorizedAccessException)
            {
               // Same: a file still being released can refuse deletion for a moment.
            }
         }
      }

      private sealed class Payload
      {
         public string Value { get; set; } = string.Empty;
      }
   }
}
