using System.IO.Compression;
using System.Text;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The app tells from the activity log whether a version was made from another one. The
   /// first cases use vaults written by Core: if it stored its log in another way, the app
   /// would only see unrelated versions, and make a conflict copy each time.
   /// </summary>
   [TestClass]
   public sealed class VaultLogTests
   {
      private const string LINE = "0123456789abcdefghijABCDEFGHIJ0123456789";

      private readonly string[] _passkeys = UnitTestsHelper.GetRandomStringArray(1);

      [TestInitialize]
      public void Initialize() => UnitTestsHelper.ClearTestEnvironment(nameof(VaultLogTests));

      [TestCleanup]
      public void Cleanup() => UnitTestsHelper.ClearTestEnvironment(nameof(VaultLogTests));

      [TestMethod]
      /*
       * A version saved here goes to another device, which opens it, changes it, or changes
       * its passkeys or its username: each of the versions that come back has its last line.
       * It stays there after more changes.
       */
      public void Case01_VersionsMadeFromIt_HaveItsLastLine()
      {
         byte[] ours = _session(_newVault(), static database => _addAndSave(database, "ours"));
         string line = VaultFingerprint.TryRead(ours)!.LastLine;
         _ = line.Should().NotBeEmpty();
         _ = VaultLog.HasLine(ours, line).Should().BeTrue();

         byte[] opened = _session(ours, static _ => { });
         byte[] changed = _session(ours, static database => _addAndSave(database, "theirs"));
         byte[] changedAgain = _session(changed, static database => _addAndSave(database, "theirs again"));
         byte[] draft = _session(ours, static database =>
         {
            _ = database.User!.AddService("draft");
            database.FlushPendingChanges();
         });
         byte[] renamed = _session(ours, static database =>
         {
            database.User!.Username = "somebody";
            database.Save();
         });
         byte[] rekeyed = _session(ours, static database =>
         {
            database.User!.Passkeys = ["another passkey"];
            database.Save();
         });

         foreach (byte[] version in (byte[][])[opened, changed, changedAgain, draft, renamed, rekeyed])
         {
            _ = VaultLog.HasLine(version, line).Should().BeTrue();
            _ = VaultLog.HasLine(ours, VaultFingerprint.TryRead(version)!.LastLine).Should().BeFalse("ours was not made from it");
         }
      }

      [TestMethod]
      /*
       * The version before ours, one that another device made from it, and another vault do
       * not hold our changes: none of them has our last line.
       */
      public void Case02_OtherVersions_DoNotHaveIt()
      {
         byte[] before = _newVault();
         byte[] ours = _session(before, static database => _addAndSave(database, "ours"));
         string line = VaultFingerprint.TryRead(ours)!.LastLine;

         byte[] theirs = _session(before, static database => _addAndSave(database, "theirs"));
         byte[] other = _newVault();

         _ = VaultLog.HasLine(before, line).Should().BeFalse();
         _ = VaultLog.HasLine(theirs, line).Should().BeFalse();
         _ = VaultLog.HasLine(other, line).Should().BeFalse();
      }

      [TestMethod]
      /*
       * The vaults of the first releases start their log with a byte order mark.
       */
      public void Case03_ByteOrderMark_IsSkipped()
      {
         byte[] vault = _withLog($"\uFEFF{_compress($$"""{"ActivityList":["{{LINE}}"]}""")}");

         _ = VaultFingerprint.TryRead(vault)!.LastLine.Should().Be(LINE);
         _ = VaultLog.HasLine(vault, LINE).Should().BeTrue();
      }

      [TestMethod]
      /*
       * What tells a version is the longest run of letters and digits of the newest line,
       * once out of the codes that JSON writes for the other characters. A short one could be
       * found by chance, so it does not count. A forged log can have names that are not even
       * text: they are other names.
       */
      [DataRow($$"""{"ActivityList":["{{LINE}}","older"]}""", LINE)]
      [DataRow($$"""{"ActivityList":["short\u002B{{LINE}}\u002Bshort"]}""", LINE)]
      [DataRow($$"""{"ActivityList":["a{{LINE}}\n{{LINE}}"]}""", $"a{LINE}")]
      [DataRow($$"""{"Other":["{{LINE}}"],"ActivityList":["b{{LINE}}"]}""", $"b{LINE}")]
      [DataRow($$"""{"ActivityList":["{{LINE}}""", LINE)]
      [DataRow($$"""{"Activity\uD800List":["b{{LINE}}"],"\uDC00":1,"ActivityList":["{{LINE}}"]}""", LINE)]
      [DataRow("""{"Activity\uD800List":1}""", "")]
      [DataRow($$"""{"ActivityList":["short","{{LINE}}"]}""", "")]
      [DataRow($$"""{"ActivityList":[],"Other":"{{LINE}}"}""", "")]
      [DataRow($$"""{"ActivityList":[null,"{{LINE}}"]}""", "")]
      [DataRow($$"""{"ActivityList":[{"a":"{{LINE}}"}]}""", "")]
      [DataRow($$"""{"Other":"{{LINE}}"}""", "")]
      [DataRow("null", "")]
      [DataRow("", "")]
      [DataRow("not JSON", "")]
      public void Case04_LastLine_IsTheLongestRunOfTheNewestLine(string json, string expected)
      {
         byte[] vault = _withLog(_compress(json));

         _ = VaultFingerprint.TryRead(vault)!.LastLine.Should().Be(expected);
         _ = VaultLog.HasLine(vault, expected).Should().Be(expected.Length != 0);
      }

      [TestMethod]
      /*
       * A log that cannot be read proves nothing, and the vault is still one: only Core can
       * tell whether it opens.
       */
      [DataRow("")]
      [DataRow("rows")]
      [DataRow("AAAA")]
      [DataRow("AAAA=AAA")]
      [DataRow("!!!!")]
      [DataRow("\uFEFF")]
      public void Case05_UnreadableLog_ProvesNothing(string log)
      {
         byte[] vault = _withLog(log);

         _ = VaultFingerprint.TryRead(vault)!.LastLine.Should().BeEmpty();
         _ = VaultLog.HasLine(vault, LINE).Should().BeFalse();
         _ = VaultLog.HasLine(vault, string.Empty).Should().BeFalse();
         _ = VaultLog.HasLine(vault, line: null).Should().BeFalse();
      }

      [TestMethod]
      /*
       * The log is read by blocks of 64 KiB: the line is found wherever it is, also when a
       * block ends in the middle of it.
       */
      public void Case06_LineAcrossTwoBlocks_IsFound()
      {
         const int blockLength = 64 * 1024;
         foreach (int start in Enumerable.Range(blockLength - (2 * LINE.Length), 3 * LINE.Length))
         {
            byte[] vault = _withLog(_compress(new string('-', start) + LINE));

            _ = VaultLog.HasLine(vault, LINE).Should().BeTrue($"it starts at {start}");
            _ = VaultLog.HasLine(vault, $"{LINE}0").Should().BeFalse($"it starts at {start}");
         }
      }

      [TestMethod]
      /*
       * A forged log of a few hundred KB can hold gigabytes: the search stops where Core
       * would refuse the log.
       */
      public void Case07_LogLongerThanCoresLimit_IsNotReadToItsEnd()
      {
         const int coresLimit = 128 * 1024 * 1024;
         byte[] block = new byte[1024 * 1024];
         Array.Fill(block, (byte)'-');
         using MemoryStream compressed = new();
         using (GZipStream gzip = new(compressed, CompressionLevel.Fastest, leaveOpen: true))
         {
            for (int length = 0; length <= coresLimit; length += block.Length)
            {
               gzip.Write(block);
            }

            gzip.Write(Encoding.ASCII.GetBytes(LINE));
         }

         byte[] vault = _withLog(Convert.ToBase64String(compressed.ToArray()));

         _ = VaultLog.HasLine(vault, LINE).Should().BeFalse();
      }

      private byte[] _newVault()
      {
         UnitTestsHelper.ClearTestEnvironment(nameof(VaultLogTests));
         UnitTestsHelper.CreateTestDatabase(_passkeys, nameof(VaultLogTests)).Close();
         return UnitTestsHelper.ReadVault(nameof(VaultLogTests));
      }

      /// <summary>What <paramref name="version"/> becomes once opened, used, then closed.</summary>
      private byte[] _session(byte[] version, Action<IDatabase> use)
      {
         File.WriteAllBytes(UnitTestsHelper.ComputeDatabaseFilePath(nameof(VaultLogTests)), version);
         IDatabase database = UnitTestsHelper.OpenTestDatabase(
            _passkeys,
            out _,
            AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile,
            nameof(VaultLogTests));
         use(database);
         database.Close();
         return UnitTestsHelper.ReadVault(nameof(VaultLogTests));
      }

      private static void _addAndSave(IDatabase database, string service)
      {
         _ = database.User!.AddService(service);
         database.Save();
      }

      private static byte[] _withLog(string log)
         => TestVault.Archive(("header", "header"), ("database", "edits"), ("activity", log));

      private static string _compress(string json)
      {
         using MemoryStream compressed = new();
         using (GZipStream gzip = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
         {
            gzip.Write(Encoding.UTF8.GetBytes(json));
         }

         return Convert.ToBase64String(compressed.ToArray());
      }
   }
}
