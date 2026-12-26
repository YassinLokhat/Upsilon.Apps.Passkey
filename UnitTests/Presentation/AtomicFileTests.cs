using System.Text;
using FluentAssertions;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class AtomicFileTests
   {
      private string _directory = string.Empty;

      private string _path => Path.Join(_directory, "config.json");

      [TestInitialize]
      public void Initialize()
         => _directory = Directory.CreateDirectory(Path.Join(Path.GetTempPath(), $"passkey-atomic-{Guid.NewGuid():N}")).FullName;

      [TestCleanup]
      public void Cleanup() => Directory.Delete(_directory, recursive: true);

      [TestMethod]
      /*
       * A write that was stopped left its temporary file, longer than the next one: the next
       * write goes through, whole, and only leaves the file itself.
       */
      public void Case01_LeftoverOfAStoppedWrite_IsReplaced()
      {
         AtomicFile.Write(_path, Encoding.UTF8.GetBytes("old"));
         File.WriteAllText($"{_path}.tmp", "a write that never ended");

         AtomicFile.Write(_path, Encoding.UTF8.GetBytes("new"));

         _ = File.ReadAllText(_path).Should().Be("new");
         _ = Directory.EnumerateFiles(_directory).Should().ContainSingle();
      }

      [TestMethod]
      /*
       * The file cannot be replaced, a directory has its name here: the write fails after a
       * few attempts. What was there stays, and nothing else does.
       */
      public void Case02_RefusedReplace_IsThrown_AndLeavesNoTemporaryFile()
      {
         string child = Path.Join(Directory.CreateDirectory(_path).FullName, "child");
         File.WriteAllText(child, "kept");

         Action write = () => AtomicFile.Write(_path, [1]);

         _ = write.Should().Throw<Exception>().Where(static ex => ex is IOException || ex is UnauthorizedAccessException);
         _ = File.ReadAllText(child).Should().Be("kept");
         _ = Directory.EnumerateFiles(_directory).Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The temporary file itself cannot be written, a directory has its name here: the
       * content is the old one.
       */
      public void Case03_RefusedTemporaryFile_KeepsTheOldContent()
      {
         AtomicFile.Write(_path, Encoding.UTF8.GetBytes("old"));
         _ = Directory.CreateDirectory($"{_path}.tmp");

         Action write = () => AtomicFile.Write(_path, Encoding.UTF8.GetBytes("new"));

         _ = write.Should().Throw<Exception>().Where(static ex => ex is IOException || ex is UnauthorizedAccessException);
         _ = File.ReadAllText(_path).Should().Be("old");
      }
   }
}
