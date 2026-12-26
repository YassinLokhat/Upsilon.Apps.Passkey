using System.IO.Compression;
using System.Text;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class VaultFingerprintTests
   {
      [TestCleanup]
      public void Cleanup() => UnitTestsHelper.ClearTestEnvironment(nameof(VaultFingerprintTests));

      [TestMethod]
      /*
       * A real vault opened then closed without a change: the file is another one, since
       * the activity log has new lines, but it holds the same data.
       */
      public void Case01_AuditRowsOnly_KeepTheSameEdits()
      {
         string[] passkeys = _createVault();
         VaultFingerprint before = VaultFingerprint.TryRead(_readVault())!;

         UnitTestsHelper.OpenTestDatabase(passkeys, out _, username: nameof(VaultFingerprintTests)).Close();

         VaultFingerprint after = VaultFingerprint.TryRead(_readVault())!;
         _ = after.Edits.Should().Be(before.Edits);
         _ = after.Content.Should().NotBe(before.Content);
      }

      [TestMethod]
      /*
       * A saved change, then a change that only reached the autosave: both are data that
       * the version before did not hold.
       */
      public void Case02_AnEditOrAnAutosave_ChangesThem()
      {
         string[] passkeys = _createVault();
         List<string> edits = [VaultFingerprint.TryRead(_readVault())!.Edits];

         IDatabase database = UnitTestsHelper.OpenTestDatabase(passkeys, out _, username: nameof(VaultFingerprintTests));
         _ = database.User!.AddService("Saved");
         database.Save();
         edits.Add(VaultFingerprint.TryRead(_readVault())!.Edits);

         _ = database.User.AddService("Autosaved");
         database.FlushPendingChanges();
         edits.Add(VaultFingerprint.TryRead(_readVault())!.Edits);
         database.Close();

         _ = edits.Should().OnlyHaveUniqueItems();
      }

      [TestMethod]
      /*
       * A vault cut at any byte, an empty file, a text, an archive that is not a vault:
       * none of them may be taken for a complete vault.
       */
      public void Case03_TruncatedOrForeignFile_IsNotAVault()
      {
         byte[] vault = TestVault.Build("edits");
         _ = VaultFingerprint.TryRead(vault).Should().NotBeNull();

         foreach (int length in Enumerable.Range(0, vault.Length))
         {
            _ = VaultFingerprint.TryRead(vault[..length]).Should().BeNull($"{length} bytes of {vault.Length}");
         }

         _ = VaultFingerprint.TryRead(Encoding.UTF8.GetBytes("not a vault")).Should().BeNull();
         _ = VaultFingerprint.TryRead(TestVault.Archive(("database", "edits"), ("activity", "row;"))).Should().BeNull("it has no header");
         _ = VaultFingerprint.TryRead([]).Should().BeNull();
      }

      [TestMethod]
      /*
       * Core writes three entries, or four with an autosave, each once. An archive with
       * anything else was not written by Core, which would refuse to open it: it must not be
       * taken for a newer version of the vault.
       */
      public void Case04_OtherEntriesThanThoseOfCore_AreNotAVault()
      {
         (string, string) header = ("header", "header");
         (string, string) database = ("database", "edits");
         (string, string) autosave = ("autosave", "draft");
         (string, string) log = ("activity", "rows");
         (string What, (string, string)[] Entries)[] others =
         [
            ("no header", [database, log]),
            ("no database", [header, log]),
            ("no log", [header, database]),
            ("no log, but an autosave", [header, database, autosave]),
            ("a log twice", [header, database, log, log]),
            ("an unknown entry", [header, database, log, ("notes.txt", "text")]),
            ("five entries", [header, database, autosave, log, ("notes.txt", "text")]),
            ("another case", [("Header", "header"), database, log]),
            ("a header longer than Core's", [("header", new string('h', (4 * 1024) + 1)), database, log]),
         ];

         _ = VaultFingerprint.TryRead(TestVault.Archive(header, database, log)).Should().NotBeNull();
         _ = VaultFingerprint.TryRead(TestVault.Archive(log, autosave, database, header)).Should().NotBeNull("their order does not matter");
         foreach ((string what, (string, string)[] entries) in others)
         {
            _ = VaultFingerprint.TryRead(TestVault.Archive(entries)).Should().BeNull(what);
         }
      }

      [TestMethod]
      /*
       * The storage changes one byte, any of them: the file is no longer a vault, or it still
       * holds the same data and the same log, when the byte only counted for a date.
       */
      public void Case05_OneWrongByteAnywhere_NeverPassesForOtherData()
      {
         byte[] vault = TestVault.Build("edits", auditRows: 3, autosave: "draft");
         VaultFingerprint whole = VaultFingerprint.TryRead(vault)!;
         int stillVaults = 0;

         for (int i = 0; i < vault.Length; i++)
         {
            byte[] wrong = [.. vault];
            wrong[i] ^= 0xFF;
            if (VaultFingerprint.TryRead(wrong) is { } read)
            {
               stillVaults++;
               _ = read.Edits.Should().Be(whole.Edits, $"byte {i}");
               _ = read.LastLine.Should().Be(whole.LastLine, $"byte {i}");
               _ = read.Content.Should().NotBe(whole.Content, $"byte {i}");
            }
         }

         _ = stillVaults.Should().BeLessThan(vault.Length / 4);
         _ = VaultFingerprint.TryRead(TestVault.Damage(vault)).Should().BeNull();
      }

      [TestMethod]
      /*
       * Something follows the archive, or it says that it has far more entries than a vault:
       * it is refused before its entries are read, which could take all the memory of a phone.
       */
      public void Case06_BytesAfterTheEnd_OrALongList_AreNotAVault()
      {
         byte[] vault = TestVault.Build("edits");
         _ = VaultFingerprint.TryRead([.. vault, 0]).Should().BeNull();
         _ = VaultFingerprint.TryRead([.. vault, .. vault]).Should().BeNull();

         byte[] commented = [.. vault, (byte)'c'];
         commented[vault.Length - 2] = 1;
         _ = VaultFingerprint.TryRead(commented).Should().BeNull("an archive can end with a comment, a vault has none");

         byte[] crowded = TestVault.Archive([.. Enumerable.Range(0, 200).Select(static i => ($"entry {i}", "x"))]);
         _ = VaultFingerprint.TryRead(crowded).Should().BeNull();
         crowded[^12] = 4;
         crowded[^11] = 0;
         _ = VaultFingerprint.TryRead(crowded).Should().BeNull("the length of the list tells the truth");

         using MemoryStream talkative = new();
         talkative.Write(vault);
         using (ZipArchive archive = new(talkative, ZipArchiveMode.Update, leaveOpen: true))
         {
            archive.Entries[0].Comment = new string('c', 5000);
         }

         _ = VaultFingerprint.TryRead(talkative.ToArray()).Should().BeNull("the entries are those of a vault, their list is not");
      }

      private static string[] _createVault()
      {
         UnitTestsHelper.ClearTestEnvironment(nameof(VaultFingerprintTests));
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         UnitTestsHelper.CreateTestDatabase(passkeys, nameof(VaultFingerprintTests)).Close();
         return passkeys;
      }

      private static byte[] _readVault() => UnitTestsHelper.ReadVault(nameof(VaultFingerprintTests));
   }
}
