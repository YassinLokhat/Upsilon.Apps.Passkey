using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class WorkingCopyTests
   {
      private const string VAULT = "vault.pku";

      private static readonly VaultRecord _record = new("content://folder", "Folder", VAULT, VAULT);

      private string _root = string.Empty;

      [TestInitialize]
      public void Initialize() => _root = Path.Join(Path.GetTempPath(), $"passkey-copies-{Guid.NewGuid():N}");

      [TestCleanup]
      public void Cleanup()
      {
         if (Directory.Exists(_root))
         {
            Directory.Delete(_root, recursive: true);
         }

         UnitTestsHelper.ClearTestEnvironment(nameof(WorkingCopyTests));
      }

      [TestMethod]
      /*
       * Core holds the private copy open and replaces it at each save. Whoever reads it
       * meanwhile, to send it to the folder, gets a complete vault each time.
       */
      public async Task Case01_Read_WhileCoreHoldsAndReplacesTheVault_IsAlwaysComplete()
      {
         UnitTestsHelper.ClearTestEnvironment(nameof(WorkingCopyTests));
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys, nameof(WorkingCopyTests));
         string file = Path.GetFullPath(database.DatabaseFile);
         WorkingCopy copy = WorkingCopy.Create(_root, _record, vault: null);
         database.Close();

         // The vault Core has open is the private copy itself.
         File.Move(file, copy.VaultPath);
         database = Upsilon.Apps.Passkey.Core.Models.Database.Open(
            UnitTestsHelper.CryptographyCenter,
            UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            copy.VaultPath,
            nameof(WorkingCopyTests));
         _ = database.Login(passkeys[0]).Should().NotBeNull();

         Task saves = Task.Run(() =>
         {
            foreach (int number in Enumerable.Range(0, 20))
            {
               _ = database.User!.AddService($"Service {number}");
               database.Save();
            }
         });

         int reads = 0;
         while (!saves.IsCompleted || reads == 0)
         {
            byte[]? vault = copy.ReadVault();
            _ = vault.Should().NotBeNull();
            _ = VaultFingerprint.TryRead(vault!).Should().NotBeNull($"read {reads} is a complete vault");
            reads++;

            // The session reads it once per save: a file held all the time could not be replaced on Windows.
            await Task.Delay(1);
         }

         await saves;
         database.Close();
      }

      [TestMethod]
      /*
       * The vault cannot be deleted, a directory has its name here: the record stays, so
       * that the next start still knows where the copy comes from.
       */
      public void Case02_Drop_DeletesTheRecordLast()
      {
         WorkingCopy copy = WorkingCopy.Create(_root, _record, vault: null);
         _ = Directory.CreateDirectory(copy.VaultPath);

         Action drop = copy.Drop;
         _ = drop.Should().Throw<Exception>().Where(static ex => ex is IOException || ex is UnauthorizedAccessException);
         _ = WorkingCopy.Enumerate(_root).Should().ContainSingle().Which.Record.Should().Be(_record);

         Directory.Delete(copy.VaultPath);
         copy.Drop();
         copy.Drop();
         _ = WorkingCopy.Enumerate(_root).Should().BeEmpty();
      }

      [TestMethod]
      /*
       * What is left beside the vault goes with it: Core's lock, and the temporary files of a
       * save and of the creation of the copy that were interrupted.
       */
      public void Case03_Drop_TakesWhatIsLeftBesideTheVault()
      {
         WorkingCopy copy = WorkingCopy.Create(_root, _record, TestVault.Build("edits"));
         File.WriteAllText($"{copy.VaultPath}.lock", string.Empty);
         File.WriteAllText($"{copy.VaultPath}.{Guid.NewGuid():N}.tmp", "half");
         File.WriteAllText($"{copy.VaultPath}.tmp", "half");

         copy.Drop();

         _ = Directory.EnumerateFileSystemEntries(_root).Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Records that cannot be used: cut short, written by hand, or with a name that leads
       * out of the directory. The vault beside them is still found.
       */
      [DataRow("")]
      [DataRow("{ \"Folder\": ")]
      [DataRow("null")]
      [DataRow("{}")]
      [DataRow("""{ "Folder": "f", "FolderName": "F", "FileName": "vault.pku", "LocalName": "../../vault.pku" }""")]
      [DataRow("""{ "Folder": "f", "FolderName": "F", "FileName": "vault.pku", "LocalName": "vault.pku", "Base": { "Content": "c" } }""")]
      [DataRow("""{ "Folder": "f", "FolderName": "F", "FileName": "vault.pku", "LocalName": "vault.pku", "Base": { "Content": "c", "Edits": "e" } }""")]
      [DataRow("""{ "Folder": "f", "FolderName": "F", "FileName": "vault.pku", "LocalName": "vault.pku", "Sending": { "Target": "vault.pku" } }""")]
      [DataRow("""{ "Folder": "f", "FolderName": "F", "FileName": "vault.pku", "LocalName": "vault.pku", "Sending": { "New": { "Content": "c", "Edits": "e", "LastLine": "l" }, "Target": "vault.pku", "Part": "p" } }""")]
      [DataRow("""{ "Folder": "f", "FolderName": "F", "FileName": "vault.pku", "LocalName": "vault.pku", "NewName": "../vault.pku" }""")]
      public void Case04_UnusableRecord_LeavesTheVaultToBeFound(string record)
      {
         WorkingCopy copy = WorkingCopy.Create(_root, _record, TestVault.Build("edits"));
         File.WriteAllText(Path.Join(Path.GetDirectoryName(copy.VaultPath), "origin.json"), record);

         WorkingCopy found = WorkingCopy.Enumerate(_root).Should().ContainSingle().Subject;

         _ = found.Record.Should().BeNull();
         _ = found.VaultPath.Should().Be(copy.VaultPath);
         _ = found.HasEdits().Should().BeTrue("nothing says that a folder has them");
      }

      [TestMethod]
      /*
       * A record written by this version is read back as it was, the write in progress
       * included, and only the app's own directories are looked at.
       */
      public void Case05_Record_IsReadBackAsItWasSaved()
      {
         VaultFingerprint version = VaultFingerprint.TryRead(TestVault.Build("edits"))!;
         VaultRecord record = _record with
         {
            Base = version,
            Sending = new VaultSending(version, VAULT, "vault (new).part", "a line", "vault (previous).pku", version.Content),
            Proof = version.LastLine,
            NewName = "renamed.pku",
         };
         WorkingCopy copy = WorkingCopy.Create(_root, _record, TestVault.Build("edits"));
         copy.Save(record);
         _ = Directory.CreateDirectory(Path.Join(_root, "something else"));

         WorkingCopy found = WorkingCopy.Enumerate(_root).Should().ContainSingle().Subject;

         _ = found.Id.Should().Be(copy.Id);
         _ = found.Record.Should().Be(record);
         _ = found.HasEdits().Should().BeFalse();
      }

      [TestMethod]
      /*
       * The vault is there but cannot be read any more: the storage damaged it. Nothing else
       * leaves it so, except the creation of a new one, which the record tells.
       */
      public void Case06_IsDamaged_OnlyWhenAVaultWasThereToLose()
      {
         byte[] vault = TestVault.Build("edits");
         VaultFingerprint version = VaultFingerprint.TryRead(vault)!;
         WorkingCopy copy = WorkingCopy.Create(_root, _record with { Base = version }, vault);
         _ = copy.IsDamaged().Should().BeFalse();

         File.WriteAllBytes(copy.VaultPath, TestVault.Damage(vault));
         _ = copy.IsDamaged().Should().BeTrue();
         copy.Save(_record with { Sending = new VaultSending(version, VAULT, "vault (new).part", string.Empty) });
         _ = copy.IsDamaged().Should().BeTrue("the vault was complete when it was being sent");
         copy.Save(_record);
         _ = copy.IsDamaged().Should().BeFalse("Core may have been creating it");

         File.WriteAllText(Path.Join(Path.GetDirectoryName(copy.VaultPath), "origin.json"), "{ cut");
         _ = WorkingCopy.Enumerate(_root).Should().ContainSingle().Which.IsDamaged().Should().BeTrue();

         File.Delete(copy.VaultPath);
         copy.Save(_record with { Base = version });
         _ = copy.IsDamaged().Should().BeFalse("its deletion was interrupted");
      }
   }
}
