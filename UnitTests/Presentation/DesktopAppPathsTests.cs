using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation
{
   /// <summary>Where a Windows host keeps its files, whether it can write to its own folder or not.</summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class DesktopAppPathsTests
   {
      private readonly RecordingLog _log = new();
      private string _root = string.Empty;
      private string _exeDirectory = string.Empty;
      private string _localAppData = string.Empty;

      [TestInitialize]
      public void Initialize()
      {
         // In full: Windows can give the temp folder under a short name (RUNNER~1),
         // which GetFullPath spells out in the paths under test.
         _root = Path.Join(Path.GetFullPath(Path.GetTempPath()), $"passkey-paths-{Guid.NewGuid():N}");
         _exeDirectory = Path.Join(_root, "exe");
         _localAppData = Path.Join(_root, "local");
         _ = Directory.CreateDirectory(_root);
         AppServices.Log = _log;
      }

      [TestCleanup]
      public void Cleanup()
      {
         AppServices.Reset();
         Directory.Delete(_root, recursive: true);
      }

      [TestMethod]
      /*
       * A program that can write to its folder keeps everything there but the logs. The
       * write it tries leaves no file, and the user's folder is not created.
      */
      public void Case01_WritableProgramFolder_IsPortable()
      {
         _ = Directory.CreateDirectory(_exeDirectory);

         DesktopAppPaths paths = new(_exeDirectory, _localAppData);

         _assertFilesIn(_exeDirectory, paths);
         _ = Directory.EnumerateFileSystemEntries(_exeDirectory).Should().BeEmpty();
         _ = Directory.Exists(_localAppData).Should().BeFalse();
         _ = _log.Messages.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A folder that does not exist stands for one the program cannot write to, which
       * a test run as root could. Everything goes to the user's folder, created at once,
       * and the log says so.
      */
      public void Case02_ProgramFolderNotWritable_UsesTheUsersFolder()
      {
         DesktopAppPaths paths = new(_exeDirectory, _localAppData);

         _assertFilesIn(Path.Join(_localAppData, "Passkey"), paths);
         _ = Directory.Exists(paths.ConfigDirectory).Should().BeTrue();
         _ = _log.Messages.Should().ContainSingle().Which
            .Should().StartWith("ERROR Exe directory is not writable").And.NotContain(_exeDirectory);
      }

      [TestMethod]
      [DataRow(null)]
      [DataRow("")]
      public void Case03_UnknownProgramFolder_UsesTheUsersFolder(string? exeDirectory)
      {
         DesktopAppPaths paths = new(exeDirectory, _localAppData);

         _assertFilesIn(Path.Join(_localAppData, "Passkey"), paths);
         _ = Directory.Exists(paths.ConfigDirectory).Should().BeTrue();
         _ = _log.Messages.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A host opens its log before it looks for its folders: what goes wrong there is logged
       * in the same place as the rest.
      */
      public void Case04_UserLogDirectory_IsThatOfTheInstance()
      {
         _ = Directory.CreateDirectory(_exeDirectory);

         DesktopAppPaths paths = new(_exeDirectory, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

         _ = DesktopAppPaths.UserLogDirectory.Should().Be(paths.LogDirectory);
      }

      private void _assertFilesIn(string directory, DesktopAppPaths paths)
      {
         _ = paths.ConfigDirectory.Should().Be(directory);
         _ = paths.ConfigFilePath.Should().Be(Path.Join(directory, "config.json"));
         _ = paths.DefaultDatabaseDirectory.Should().Be(Path.Join(directory, "raw"));
         _ = paths.OfflineLeakFilterPath.Should().Be(Path.Join(directory, "pwned-ntlm.pkbf"));
         _ = paths.CacheDirectory.Should().Be(Path.Join(directory, "cache"));
         _ = paths.LogDirectory.Should().Be(Path.Join(_localAppData, "Passkey", "logs"));
      }
   }
}
