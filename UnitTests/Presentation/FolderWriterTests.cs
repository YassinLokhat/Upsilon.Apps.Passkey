using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;

namespace UnitTests.Presentation
{
   /// <summary>
   /// One write of a private copy to the user's folder, while other devices change that
   /// folder and the folder fails. What a stopped app leaves is in <see cref="FolderRecoveryTests"/>.
   /// </summary>
   [TestClass]
   public sealed class FolderWriterTests
   {
      private const string VAULT = "vault.pku";
      private const string PART = "vault (new 2026-12-23 12-00-00).part";
      private const string PREVIOUS = "vault (previous 2026-12-23 12-00-00).pku";
      private const string CONFLICT = "vault (conflict 2026-12-23 12-00-00).pku";

      private readonly InMemoryVaultFolders _folders = new();
      private readonly string _root = Path.Join(Path.GetTempPath(), $"passkey-copies-{Guid.NewGuid():N}");

      private FolderWriter _writer => new(_folders, new ManualTimeProvider());

      [TestCleanup]
      public void Cleanup()
      {
         if (Directory.Exists(_root))
         {
            Directory.Delete(_root, recursive: true);
         }
      }

      [TestMethod]
      /*
       * An ordinary save: the folder holds the new version, alone, and the record says so.
       */
      public void Case01_Save_LeavesTheVaultAloneInTheFolder()
      {
         WorkingCopy copy = _checkOut();
         byte[] saved = _edit(copy, "new");

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);

         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _folders.Peek(VAULT).Should().Equal(saved);
         _ = copy.Record!.Base.Should().Be(VaultFingerprint.TryRead(saved));
         _ = copy.Record.Sending.Should().BeNull();
      }

      [TestMethod]
      /*
       * Every call of a save, in order. The only file ever written is one it creates, and
       * nothing comes between the two renames: the vault has no name of its own meanwhile.
       */
      public void Case02_Save_NeverWritesIntoAnExistingFile()
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");

         _ = _writer.Send(copy, isOpen: true);

         _ = _folders.Calls.Should().Equal(
            "List",
            $"Read {VAULT}",
            $"Create {PART}",
            $"Read {PART}",
            $"Rename {VAULT} > {PREVIOUS}",
            $"Rename {PART} > {VAULT}",
            $"Sync {VAULT}",
            $"Read {PREVIOUS}",
            $"Delete {PREVIOUS}");
      }

      [TestMethod]
      /*
       * A power cut can undo the renames of the folder until they are synced: until then,
       * the record still tells the write in progress.
       */
      public void Case03_Save_SyncsTheVaultBeforeTheRecordSaysSo()
      {
         WorkingCopy copy = _checkOut();
         VaultFingerprint before = copy.Record!.Base!;
         _ = _edit(copy, "new");
         List<VaultRecord> records = [];
         _folders.BeforeCall = _ => records.Add(WorkingCopy.Enumerate(_root).Single().Record!);

         _ = _writer.Send(copy, isOpen: true);

         int create = _folders.Calls.IndexOf($"Create {PART}");
         _ = records.Take(create).Should().OnlyContain(static record => record.Sending == null);
         _ = records.Skip(create).Should().OnlyContain(record => record.Sending != null && record.Base == before);
         _ = WorkingCopy.Enumerate(_root).Single().Record!.Sending.Should().BeNull();
      }

      [TestMethod]
      /*
       * The storage is full, or its app stops, in the middle of the new file: the vault of
       * the folder is not touched. The next try cleans up, then succeeds.
       */
      public void Case04_CutWrite_KeepsTheOldVault()
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         _folders.CutCreateAt = 40;

         _ = _sending(copy).Should().Throw<VaultFolderException>();
         _ = _editsInFolder().Should().Equal((PART, null), (VAULT, "old"));

         _folders.CutCreateAt = null;
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((VAULT, "new"));
      }

      [TestMethod]
      /*
       * The storage writes one wrong byte, and says nothing: the file still looks like a
       * vault, but not like the one that was sent.
       */
      public void Case05_SilentCorruption_IsSeenByTheReadBack()
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         _folders.CorruptCreate = true;

         _ = _sending(copy).Should().Throw<VaultFolderException>();
         _ = _editsInFolder().Should().Equal((VAULT, "old"));

         _folders.CorruptCreate = false;
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((VAULT, "new"));
      }

      [TestMethod]
      /*
       * Changed here and elsewhere: both versions stay, and the session goes on in its own
       * file.
       */
      public void Case06_ChangedElsewhere_WithEdits_MakesAConflictCopy()
      {
         WorkingCopy copy = _checkOut();
         _ = _editElsewhere("theirs");
         _ = _edit(copy, "new");

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Conflict);
         _ = _editsInFolder().Should().Equal((CONFLICT, "new"), (VAULT, "theirs"));
         _ = copy.Record!.FileName.Should().Be(CONFLICT);

         _ = _edit(copy, "newer");
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((CONFLICT, "newer"), (VAULT, "theirs"));
      }

      [TestMethod]
      /*
       * Changed elsewhere, only opened here: new lines of the activity log are not worth a
       * second vault. Theirs stays as it is.
       */
      public void Case07_ChangedElsewhere_WithoutEdits_KeepsTheirs()
      {
         WorkingCopy copy = _checkOut();
         byte[] theirs = _editElsewhere("theirs");
         _ = _edit(copy, "old", auditRows: 5);

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Superseded);

         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _folders.Peek(VAULT).Should().Equal(theirs);
      }

      [TestMethod]
      /*
       * Another device changes the vault right before it is set aside: its version gets its
       * name back, and ours goes next to it.
       */
      public void Case08_ChangedBetweenTheCheckAndTheRename_TheirVersionGetsItsNameBack()
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         _folders.Once($"Rename {VAULT} >", () => _editElsewhere("theirs"));

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Conflict);

         _ = _editsInFolder().Should().Equal((CONFLICT, "new"), (VAULT, "theirs"));
      }

      [TestMethod]
      /*
       * Another device gives the vault a new file between the two renames, when the folder
       * has none. It was not made from the version set aside: ours, which replaces that one,
       * stays next to theirs, even when it has nothing new but its activity log.
       */
      [DataRow("new")]
      [DataRow("old")]
      public void Case09_NameTakenDuringTheSwap_KeepsBoth(string edits)
      {
         WorkingCopy copy = _checkOut();
         byte[] ours = _edit(copy, edits, auditRows: 5);
         _folders.Once($"Rename {PART} >", () => _folders.Put(VAULT, TestVault.Build("theirs")));

         _ = _writer.Send(copy, isOpen: true);

         _ = _editsInFolder().Should().Equal((CONFLICT, edits), (VAULT, "theirs"));
         _ = _folders.Peek(CONFLICT).Should().Equal(ours);
         _ = copy.Record!.FileName.Should().Be(CONFLICT, "the session goes on in its own file, and the user is told");
      }

      [TestMethod]
      /*
       * The vault was removed from the folder, and this session holds changes that nothing
       * else has.
       */
      public void Case10_Missing_WithEdits_IsPutBack()
      {
         WorkingCopy copy = _checkOut();
         _folders.Remove(VAULT);
         _ = _edit(copy, "new");

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Restored);

         _ = _editsInFolder().Should().Equal((VAULT, "new"));
      }

      [TestMethod]
      /*
       * The vault was removed from the folder, and this session changed nothing: it is not
       * brought back.
       */
      public void Case11_Missing_WithoutEdits_StaysMissing()
      {
         WorkingCopy copy = _checkOut();
         _folders.Remove(VAULT);
         _ = _edit(copy, "old", auditRows: 5);

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Gone);

         _ = _folders.NamesIn().Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The file of the folder is no longer a complete vault, whoever did that: it is not
       * touched, and a complete version is put next to it, even without a change.
       */
      [DataRow("new", 0)]
      [DataRow("old", 30)]
      [DataRow("old", null)]
      public void Case12_DamagedVault_IsLeftAlone_WithACompleteCopyBesideIt(string edits, int? length)
      {
         WorkingCopy copy = _checkOut();
         byte[] theirs = _editElsewhere("theirs");
         byte[] damaged = length is { } cut ? theirs[..cut] : TestVault.Damage(theirs);
         _folders.Put(VAULT, damaged);
         _ = _edit(copy, edits, auditRows: 5);

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Damaged);

         _ = _editsInFolder().Should().Equal((CONFLICT, edits), (VAULT, null));
         _ = _folders.Peek(VAULT).Should().Equal(damaged);
      }

      [TestMethod]
      /*
       * The access was withdrawn, or the storage does not answer: the private copy keeps
       * the changes, and the next try writes them.
       */
      [DataRow(true)]
      [DataRow(false)]
      public void Case13_AccessWithdrawn_KeepsThePrivateCopy(bool isWithdrawn)
      {
         WorkingCopy copy = _checkOut();
         byte[] saved = _edit(copy, "new");
         (_folders.Revoked, _folders.Offline) = (isWithdrawn, !isWithdrawn);

         _ = _sending(copy).Should().Throw<VaultFolderException>()
            .Which.Issue.Should().Be(isWithdrawn ? VaultFolderIssue.AccessLost : VaultFolderIssue.Failed);
         _ = copy.ReadVault().Should().Equal(saved);

         (_folders.Revoked, _folders.Offline) = (false, false);
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((VAULT, "new"));
      }

      [TestMethod]
      /*
       * Nothing new since the last write: the folder is not even read. And when it already
       * holds this very version, which the record did not know, only the record changes.
       */
      public void Case14_SameContent_IsNotWrittenAgain()
      {
         WorkingCopy copy = _checkOut();
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Nothing);
         _ = _folders.Calls.Should().BeEmpty();

         _folders.Put(VAULT, _edit(copy, "new"));
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);

         _ = _folders.Calls.Should().Equal("List", $"Read {VAULT}");
         _ = copy.Record!.Base!.Content.Should().Be(VaultFingerprint.HashOf(_folders.Peek(VAULT)!));
      }

      [TestMethod]
      /*
       * The version that was replaced cannot be deleted: the save succeeded all the same.
       * The next write tries once more, and is written whatever becomes of it.
       */
      public void Case15_RefusedDeletion_IsTriedOnceMore_AndNeverBlocksASave()
      {
         WorkingCopy copy = _checkOut();
         _folders.RefuseDelete = true;
         _ = _edit(copy, "new");
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((PREVIOUS, "old"), (VAULT, "new"));

         _ = _edit(copy, "newer");
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _folders.Calls.Count(static call => call == $"Delete {PREVIOUS}").Should().Be(2);
         _ = _editsInFolder().Should().Contain((VAULT, "newer")).And.HaveCount(3, "each version that could not be deleted is complete");

         _folders.RefuseDelete = false;
         _ = _edit(copy, "newest");
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((PREVIOUS, "old"), (VAULT, "newest"));
      }

      [TestMethod]
      /*
       * The vault is changed elsewhere during each of the two tries: the write gives up
       * rather than race the other device. Everything is still there for the next one.
       */
      public void Case16_FolderChangingTwice_GivesUpAndKeepsThePrivateCopy()
      {
         WorkingCopy copy = _checkOut();
         byte[] saved = _edit(copy, "new");
         int openings = 0;
         _folders.BeforeCall = call =>
         {
            // Opened elsewhere, each time: only the activity log grows.
            if (_folders.Calls[call - 1] == $"Rename {VAULT} > {PREVIOUS}")
            {
               _ = _editElsewhere("old", auditRows: 2 + openings++);
            }
         };

         _ = _sending(copy).Should().Throw<VaultFolderException>();
         _ = openings.Should().Be(2);
         _ = copy.ReadVault().Should().Equal(saved);

         _folders.BeforeCall = null;
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((VAULT, "new"));
      }

      [TestMethod]
      /*
       * Opened elsewhere without a change, changed here: their activity log is dropped, and
       * there is one vault. A conflict needs changes on both sides.
       */
      public void Case17_OnlyOpenedElsewhere_IsNotAConflict()
      {
         WorkingCopy copy = _checkOut();
         _ = _editElsewhere("old", auditRows: 9);
         _ = _edit(copy, "new");

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);

         _ = _editsInFolder().Should().Equal((VAULT, "new"));
      }

      [TestMethod]
      /*
       * The folder already holds the same changes, in a version opened since: it is kept,
       * and becomes the one the next save replaces.
       */
      public void Case18_SameEditsOpenedElsewhere_AreNotWrittenAgain()
      {
         WorkingCopy copy = _checkOut();
         _folders.Put(VAULT, _edit(copy, "new"));
         _ = _editElsewhere("new", auditRows: 9);

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Superseded);
         _ = _folders.Calls.Should().Equal("List", $"Read {VAULT}");

         _ = _edit(copy, "newer");
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _ = _editsInFolder().Should().Equal((VAULT, "newer"));
      }

      [TestMethod]
      /*
       * The file was renamed elsewhere, only the case of its name: it is the same vault, and
       * it keeps the name it has now.
       */
      public void Case19_NameInAnotherCase_IsTheSameVault()
      {
         WorkingCopy copy = _checkOut();
         byte[] vault = _folders.Peek(VAULT)!;
         _folders.Remove(VAULT);
         _folders.Put("Vault.PKU", vault);
         _ = _edit(copy, "new");

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);

         _ = _editsInFolder().Should().Equal(("Vault.PKU", "new"));
      }

      [TestMethod]
      /*
       * A file too long for a vault has taken its place: it is not read whole, not touched,
       * and ours goes next to it.
       */
      public void Case20_FileTooLongForAVault_IsLeftAlone()
      {
         WorkingCopy copy = _checkOut();
         _folders.Put(VAULT, new byte[FolderWriter.MaxVaultBytes + 1]);
         _ = _edit(copy, "new");

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Damaged);

         _ = _editsInFolder().Should().Equal((CONFLICT, "new"), (VAULT, null));
      }

      [TestMethod]
      /*
       * The private copy of an open vault cannot be read: nothing is sent, and it is said.
       * Without a session, there is simply nothing to send.
       */
      public void Case21_MissingPrivateCopy_IsAFailureOnlyWhileTheVaultIsOpen()
      {
         WorkingCopy copy = _checkOut();
         File.Delete(copy.VaultPath);

         _ = _sending(copy).Should().Throw<IOException>();
         _ = _folders.Calls.Should().BeEmpty("Core may be deleting this very vault");
         _ = _writer.Send(copy, isOpen: false).Should().Be(SendResult.Nothing);
         _ = _editsInFolder().Should().Equal((VAULT, "old"));
      }

      [TestMethod]
      /*
       * This session has saved, then another device puts there a version that was not made
       * from it: the one of before, or another one made from that one. The session has
       * nothing new to write, but its changes are no longer in the vault: they go next to it.
       */
      [DataRow("old")]
      [DataRow("theirs")]
      public void Case22_ReplacedByAVersionWithoutOurSave_KeepsBoth(string theirs)
      {
         WorkingCopy copy = _checkOut();
         byte[] before = _folders.Peek(VAULT)!;
         _ = _edit(copy, "new");
         _ = _writer.Send(copy, isOpen: true);
         _folders.Put(VAULT, theirs == "old" ? before : TestVault.Build(theirs, from: before));

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Conflict);

         _ = _editsInFolder().Should().Equal((CONFLICT, "new"), (VAULT, theirs));
      }

      [TestMethod]
      /*
       * Same, but theirs was made from ours: it has our changes, and there is one vault.
       * Changed again here, it is a conflict as usual.
       */
      public void Case23_ReplacedByAVersionMadeFromOurs_IsNotAConflict()
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         _ = _writer.Send(copy, isOpen: true);
         _ = _editElsewhere("theirs");

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Superseded);
         _ = _edit(copy, "new", auditRows: 5);
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Superseded);
         _ = _editsInFolder().Should().Equal((VAULT, "theirs"));

         _ = _edit(copy, "newer");
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Conflict);
         _ = _editsInFolder().Should().Equal((CONFLICT, "newer"), (VAULT, "theirs"));
      }

      [TestMethod]
      /*
       * This session has saved, then the vault is removed: as long as the vault is open, it
       * is put back. Once the session is over, whoever removed it meant to.
       */
      [DataRow(true)]
      [DataRow(false)]
      public void Case24_RemovedAfterASave_IsPutBackOnlyWhileTheVaultIsOpen(bool isOpen)
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         _ = _writer.Send(copy, isOpen: true);
         _folders.Remove(VAULT);

         _ = _writer.Send(copy, isOpen).Should().Be(isOpen ? SendResult.Restored : SendResult.Gone);

         _ = _editsInFolder().Should().Equal(isOpen ? [(VAULT, "new")] : []);
      }

      [TestMethod]
      /*
       * The folder failed while the vault was being put back: no change waits, but the
       * folder has nothing at all. It is a failure, and the next start puts it back.
       */
      public void Case25_InterruptedPutBack_IsFinishedAtTheNextStart()
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         _ = _writer.Send(copy, isOpen: true);
         _folders.Remove(VAULT);
         _folders.CutCreateAt = 40;
         _ = _sending(copy).Should().Throw<VaultFolderException>();
         _ = copy.HasEdits().Should().BeTrue();

         _folders.CutCreateAt = null;
         _ = _writer.Send(copy, isOpen: false).Should().Be(SendResult.Written);

         _ = _editsInFolder().Should().Equal((VAULT, "new"));
      }

      [TestMethod]
      /*
       * The folder is full, and only lines of the activity log wait: the user has nothing to
       * lose, and is not bothered. The next write brings them.
       */
      public void Case26_RefusedWriteWithoutEdits_IsPostponed()
      {
         WorkingCopy copy = _checkOut();
         byte[] opened = _edit(copy, "old", auditRows: 5);
         _folders.CutCreateAt = 0;

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Postponed);
         _ = _folders.Peek(VAULT).Should().Equal(TestVault.Build("old"));

         _folders.CutCreateAt = null;
         _ = _writer.Send(copy, isOpen: false).Should().Be(SendResult.Written);
         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _folders.Peek(VAULT).Should().Equal(opened);
      }

      [TestMethod]
      /*
       * Someone else's files have the names this write would use, already or at the last
       * moment. It takes other names, and touches none of theirs.
       */
      [DataRow(true)]
      [DataRow(false)]
      public void Case27_NamesOfTheWriteAlreadyTaken_AreLeftAlone(bool isAtTheLastMoment)
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         void Put(string name) => _folders.Put(name, TestVault.Build("someone else"));
         if (isAtTheLastMoment)
         {
            _folders.Once("Create", () => Put(PART));
         }
         else
         {
            Put(PART);
            Put(PREVIOUS);
         }

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);

         _ = _folders.Peek(VAULT).Should().Equal(copy.ReadVault());
         _ = _editsInFolder().Where(static file => file.Name != VAULT).Should().OnlyContain(static file => file.Edits == "someone else")
            .And.HaveCount(isAtTheLastMoment ? 1 : 2);
      }

      [TestMethod]
      /*
       * Each call of a save refused in turn: the save is a success or a failure, and the next
       * one leaves the vault alone in the folder. A version that could not be deleted then
       * goes too.
       */
      public void Case28_AnyCallRefused_TheNextWriteLeavesTheVaultAlone()
      {
         WorkingCopy copy = _checkOut();
         _ = _edit(copy, "new");
         _ = _writer.Send(copy, isOpen: true);
         int calls = _folders.Calls.Count;

         foreach (int call in Enumerable.Range(1, calls))
         {
            copy = _checkOut();
            byte[] saved = _edit(copy, "new");
            _folders.Restart();
            _folders.RefuseAt = call;
            string refused = "nothing";
            try
            {
               _ = _writer.Send(copy, isOpen: true);
            }
            catch (VaultFolderException)
            {
               refused = _folders.Calls[call - 1];
            }

            _folders.RefuseAt = null;
            _ = _writer.Send(copy, isOpen: false);

            _ = _folders.NamesIn().Should().Equal([VAULT], $"call {call} was refused, which stopped {refused}");
            _ = _folders.Peek(VAULT).Should().Equal(saved);
            _ = copy.Record!.Sending.Should().BeNull();
         }
      }

      [TestMethod]
      /*
       * A file cannot take the name it was given, then cannot take back its own: nothing can
       * be said of the folder, so the write fails.
       */
      public void Case29_RenameThatCannotBeUndone_IsAFailure()
      {
         _folders.Put("a.pku", [1]);
         _folders.Put("b.pku", [2]);
         _ = _writer.TryRename(InMemoryVaultFolders.Folder, "a.pku", "b.pku").Should().BeFalse();
         _ = _folders.Peek("a.pku").Should().Equal([1], "it has its name back");

         _folders.Once("Rename b (1).pku", () => _folders.Put("a.pku", [3]));
         Action rename = () => _writer.TryRename(InMemoryVaultFolders.Folder, "a.pku", "b.pku");

         _ = rename.Should().Throw<VaultFolderException>();
         _ = _folders.NamesIn().Should().HaveCount(3, "no file is lost");
      }

      [TestMethod]
      /*
       * Only lines of the activity log are being written when another device puts there a
       * version made from the same one: it has all there is to have, and stays alone.
       */
      public void Case30_ChangedDuringAWriteWithoutEdits_KeepsTheirsOnly()
      {
         WorkingCopy copy = _checkOut();
         byte[] theirs = TestVault.Build("theirs", from: _folders.Peek(VAULT));
         _ = _edit(copy, "old", auditRows: 5);
         _folders.Once($"Rename {PART} >", () => _folders.Put(VAULT, theirs));

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Superseded);

         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _folders.Peek(VAULT).Should().Equal(theirs);
      }

      [TestMethod]
      /*
       * The activity log is full, so a save adds no line to it: its newest line is also in
       * the version it replaces, and tells nothing. That version put back is still seen.
       */
      public void Case31_SaveWithoutANewLine_StillSeesAnOlderVersionPutBack()
      {
         WorkingCopy copy = _checkOut();
         byte[] before = _folders.Peek(VAULT)!;
         _ = _edit(copy, "new", auditRows: 0);
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Written);
         _folders.Put(VAULT, before);

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Conflict);

         _ = _editsInFolder().Should().Equal((CONFLICT, "new"), (VAULT, "old"));
      }

      [TestMethod]
      /*
       * The folder already held the changes of this session, which had nothing to write. An
       * older version then takes their place: they go next to it, as if written here.
       */
      public void Case32_SameEditsFoundThere_ThenAnOlderVersion_KeepsBoth()
      {
         WorkingCopy copy = _checkOut();
         byte[] before = _folders.Peek(VAULT)!;
         _folders.Put(VAULT, _edit(copy, "new"));
         _ = _editElsewhere("new", auditRows: 9);
         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Superseded);
         _folders.Put(VAULT, before);

         _ = _writer.Send(copy, isOpen: true).Should().Be(SendResult.Conflict);

         _ = _editsInFolder().Should().Equal((CONFLICT, "new"), (VAULT, "old"));
      }

      /// <summary>A folder with a vault, and its private copy, as after an opening.</summary>
      private WorkingCopy _checkOut()
      {
         byte[] vault = TestVault.Build("old");
         _folders.Put(VAULT, vault);
         return WorkingCopy.Create(
            _root,
            new VaultRecord(InMemoryVaultFolders.Folder, InMemoryVaultFolders.FolderName, VAULT, VAULT, VaultFingerprint.TryRead(vault)),
            vault);
      }

      /// <summary>As Core does: the activity log goes on.</summary>
      private static byte[] _edit(WorkingCopy copy, string edits, int auditRows = 2)
      {
         byte[] vault = TestVault.Build(edits, auditRows, from: File.ReadAllBytes(copy.VaultPath));
         File.WriteAllBytes(copy.VaultPath, vault);
         return vault;
      }

      /// <summary>Another device opens the vault of the folder, changes it or not, and saves it there.</summary>
      private byte[] _editElsewhere(string edits, int auditRows = 2)
      {
         byte[] vault = TestVault.Build(edits, auditRows, from: _folders.Peek(VAULT));
         _folders.Put(VAULT, vault);
         return vault;
      }

      private Action _sending(WorkingCopy copy) => () => _ = _writer.Send(copy, isOpen: true);

      /// <summary>Each file of the folder, with what the user typed in it; <c>null</c> when it is not a complete vault.</summary>
      private IEnumerable<(string Name, string? Edits)> _editsInFolder()
         => _folders.NamesIn().Select(name => (name, TestVault.EditsOf(_folders.Peek(name))));
   }
}
