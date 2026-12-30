using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace UnitTests.Presentation
{
   /// <summary>
   /// What the app does with the folder a user picked: open, create, rename, delete and add
   /// vaults, and send later what the folder refused.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class FolderVaultsTests
   {
      private const string FOLDER = InMemoryVaultFolders.Folder;
      private const string OTHER_FOLDER = "content://other/tree";
      private const string OTHER_NAME = "Other";
      private const string VAULT = FolderHost.Vault;
      private const string CONFLICT_LABEL = "(conflict 2026-12-23 12-00-00).pku";
      private const string CONFLICT = $"vault {CONFLICT_LABEL}";
      private const string PART = "vault (new 2026-12-23 09-00-00).part";

      private static readonly MoveReport _nothingMoved = new(NewFolderName: null, string.Empty);

      private FolderHost _host = null!;

      private InMemoryVaultFolders _folders => _host.Folders;

      [TestInitialize]
      public void Initialize()
      {
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         AppServices.Reset();
         _host = new FolderHost();
         _folders.Put(VAULT, TestVault.Build("old"));
      }

      [TestCleanup]
      public void Cleanup()
      {
         AppServices.Reset();
         _host.Dispose();
      }

      [TestMethod]
      /*
       * The folder is the reference: what another device wrote since the last session is
       * what opens, never an older private copy.
       */
      public async Task Case01_Open_AlwaysReadsTheFolderAgain()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = FolderHost.EditsOpen(source).Should().Be("old");
         _ = source.DisplayName.Should().Be(VAULT);
         _ = source.Location.Should().Be($"{InMemoryVaultFolders.FolderName} /\u200E {VAULT}", "it is shown to the user, unlike the address");
         _ = await FolderHost.CloseAsync(source);

         _host.EditElsewhere("theirs");
         source = await _host.OpenAsync();

         _ = FolderHost.EditsOpen(source).Should().Be("theirs");
         _ = _host.LastCheckout.Should().Be(VaultCheckoutResult.Fresh);
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * The app was stopped before the folder had the last changes. The next opening sends
       * them first, then opens what the folder holds; and says so, unless there was nothing
       * but new lines of the activity log.
       */
      [DataRow("new", true)]
      [DataRow("old", false)]
      public async Task Case02_Open_AfterAKill_RecoversThenOpens(string edits, bool isTold)
      {
         await _saveThenGetKilledAsync(edits, auditRows: 5);

         IVaultSource source = await _host.OpenAsync();

         _ = _host.LastCheckout.Should().Be(isTold ? VaultCheckoutResult.RecoveredLocalChanges : VaultCheckoutResult.Fresh);
         _ = FolderHost.EditsOpen(source).Should().Be(edits);
         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _host.PrivateCopies.Should().ContainSingle("the one of the interrupted session is gone");
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * Same, but another device changed the vault in between: theirs opens, and the user is
       * told which file holds the changes of the interrupted session.
       */
      public async Task Case03_Open_AfterAKillAndAChangeElsewhere_TellsWhereTheChangesAre()
      {
         await _saveThenGetKilledAsync("new");
         _host.EditElsewhere("theirs");

         IVaultSource source = await _host.OpenAsync();

         _ = _host.LastCheckout.Should().Be(VaultCheckoutResult.StaleCopyKeptAsConflict);
         _ = source.ConflictLabel.Should().Be(CONFLICT_LABEL);
         _ = FolderHost.EditsOpen(source).Should().Be("theirs");
         _ = _host.EditsIn(CONFLICT).Should().Be("new");
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * The folder does not answer: the vault does not open, and the changes of the
       * interrupted session stay on the device until it does.
       */
      public async Task Case04_Open_WithTheFolderOffline_FailsAndKeepsTheEdits()
      {
         await _saveThenGetKilledAsync("new");
         _folders.Offline = true;

         Func<Task> opening = () => _host.OpenAsync();
         _ = await opening.Should().ThrowAsync<VaultFolderException>();
         _ = _host.State.PrivateEdits.Should().Equal("new");

         _folders.Offline = false;
         IVaultSource source = await _host.OpenAsync();
         _ = FolderHost.EditsOpen(source).Should().Be("new");
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * The file of the folder is not a vault: it does not open, nothing is written, and no
       * private copy is made of it.
       */
      public async Task Case05_Open_ADamagedVault_ChangesNothing()
      {
         byte[] damaged = TestVault.Build("old")[..40];
         _folders.Put(VAULT, damaged);

         Func<Task> opening = () => _host.OpenAsync();
         _ = await opening.Should().ThrowAsync<CorruptedSourceException>();

         _ = _folders.Peek(VAULT).Should().Equal(damaged);
         _ = _host.State.Private.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Once the folder holds the last version, nothing of the vault stays in the app.
       */
      public async Task Case06_CleanClose_LeavesNothingPrivate()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");

         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Written);

         _ = _host.EditsIn().Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * A creation that fails, or that is cancelled before the session ends, leaves the
       * folder as it was: the new vault only goes there once complete.
       */
      public async Task Case07_NewVault_FailedCreation_LeavesTheFolderUntouched()
      {
         IVaultSource failed = await _host.CreateAsync("new.pku");
         await FolderHost.DisposeAsync(failed);

         IVaultSource cancelled = await _host.CreateAsync("new.pku");
         _ = _host.Save(cancelled, "created");
         await FolderHost.DisposeAsync(cancelled);

         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _host.PrivateCopies.Should().BeEmpty();

         IVaultSource created = await _host.CreateAsync("new.pku");
         _ = _host.Save(created, "created");
         _ = (await FolderHost.CloseAsync(created)).Should().Be(VaultWriteBackResult.Written);
         _ = _host.EditsIn("new.pku").Should().Be("created");
      }

      [TestMethod]
      /*
       * A vault takes a new name only when it is free, and one the app can open.
       */
      public async Task Case08_Rename_NeverReplacesAnotherVault()
      {
         byte[] other = TestVault.Build("other");
         _folders.Put("Taken.pku", other);
         IVaultSource source = await _host.OpenAsync();

         _ = (await FolderHost.RenameAsync(source, "taken.pku")).Should().BeFalse("a folder may not tell the case apart");
         _ = (await FolderHost.RenameAsync(source, "../free.pku")).Should().BeFalse();
         _ = _folders.Peek("Taken.pku").Should().Equal(other);

         _ = (await FolderHost.RenameAsync(source, "free.pku")).Should().BeTrue();
         _ = source.Location.Should().Be($"{InMemoryVaultFolders.FolderName} /\u200E free.pku");
         _ = _folders.Calls.Should().Contain("Sync free.pku");

         // The session can still save: it follows the vault.
         _ = _host.Save(source, "new");
         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Written);
         _ = source.ConflictLabel.Should().BeNull();
         _ = _folders.NamesIn().Should().Equal("Taken.pku", "free.pku");
         _ = _host.EditsIn("free.pku").Should().Be("new");
      }

      [TestMethod]
      /*
       * The user deletes the vault that is open: this very version, or one that is already
       * gone. A version changed elsewhere is not the one they asked to delete.
       */
      public async Task Case09_Delete_RefusesAVaultChangedElsewhere()
      {
         IVaultSource source = await _host.OpenAsync();
         _host.EditElsewhere("theirs");
         _ = (await _host.DeleteAsync(source)).Should().BeFalse();
         await FolderHost.DisposeAsync(source);
         _ = _host.EditsIn().Should().Be("theirs");
         _ = _host.PrivateCopies.Should().BeEmpty();

         source = await _host.OpenAsync();
         _host.RemoveElsewhere();
         _ = (await _host.DeleteAsync(source)).Should().BeTrue("it is gone, as asked");
         await FolderHost.DisposeAsync(source);

         _folders.Put(VAULT, TestVault.Build("old"));
         source = await _host.OpenAsync();
         _ = (await _host.DeleteAsync(source)).Should().BeTrue();
         await FolderHost.DisposeAsync(source);
         _ = _folders.NamesIn().Should().BeEmpty();
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Core did not delete its own file: it may hold what the folder lacks. Nothing is
       * deleted in the folder, and the last changes stay on the device until they are there.
       */
      public async Task Case10_Delete_WhileCoreStillHasItsFile_DeletesNothing()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");

         Func<Task> deletion = () => AppServices.Session.RunSourceOperationAsync(() => source.DeleteAsync());
         _ = await deletion.Should().ThrowAsync<InvalidOperationException>();
         await FolderHost.DisposeAsync(source);

         _ = _host.EditsIn().Should().Be("old");
         _ = _host.State.PrivateEdits.Should().Equal("new");
         _ = (await _host.Vaults.GetUnsentAsync(send: true)).Left.Should().BeEmpty();
         _ = _host.EditsIn().Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A folder just picked goes through each step of a save, with a small file: one that is
       * read-only, or that changes the names it is given, cannot hold a vault. Nothing is
       * left in it.
       */
      public async Task Case11_CheckFolder_RefusesReadOnlyAndRenamingFolders_AndLeavesNothing()
      {
         Func<Task> check = () => _host.Vaults.CheckFolderAsync(FOLDER);

         _ = await check.Should().NotThrowAsync();
         _ = _folders.Calls.Should().NotContain(static call => call.Contains(".pku"), "another device may list the vaults meanwhile");

         _folders.ReadOnly = true;
         _ = await check.Should().ThrowAsync<VaultFolderException>();

         _folders.ReadOnly = false;
         _folders.AlterName = static name => name.Replace(' ', '_');
         _ = await check.Should().ThrowAsync<VaultFolderException>();

         _folders.AlterName = static name => name.Replace("previous", "former");
         _ = await check.Should().ThrowAsync<VaultFolderException>();

         _ = _folders.NamesIn().Should().Equal(VAULT);
      }

      [TestMethod]
      /*
       * A vault picked elsewhere is copied into the folder: only a complete one, under a
       * name that is free. A copy cut short does not stay.
       */
      public async Task Case12_Add_CopiesOnlyACompleteVault_AndNeverReplacesOne()
      {
         byte[] vault = TestVault.Build("added");

         Func<Task> damaged = () => _host.Vaults.AddAsync(FOLDER, "added.pku", vault[..40]);
         _ = await damaged.Should().ThrowAsync<CorruptedSourceException>();
         Func<Task> unusable = () => _host.Vaults.AddAsync(FOLDER, "added.zip", vault);
         _ = await unusable.Should().ThrowAsync<ArgumentException>("the folder is not what refuses it");
         _ = (await _host.Vaults.AddAsync(FOLDER, "VAULT.pku", vault)).Should().BeFalse("the folder has that name");
         _ = _folders.Calls.Should().NotContain(static call => call.StartsWith("Create", StringComparison.Ordinal));

         _folders.CutCreateAt = 40;
         Func<Task> cut = () => _host.Vaults.AddAsync(FOLDER, "added.pku", vault);
         _ = await cut.Should().ThrowAsync<VaultFolderException>();
         _folders.CutCreateAt = null;
         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _host.EditsIn().Should().Be("old");

         _ = (await _host.Vaults.AddAsync(FOLDER, "added.pku", vault)).Should().BeTrue();
         _ = (await _host.Vaults.ListVaultsAsync(FOLDER)).Should().Equal("added.pku", VAULT);
         _ = _folders.Peek("added.pku").Should().Equal(vault);
      }

      [TestMethod]
      /*
       * The access to the folder is lost for good: the last changes go to another folder.
       * The private copy is only deleted once that one holds them.
       */
      public async Task Case13_Unsent_MovedToAnotherFolder_IsDeletedHereOnlyOnceReadBack()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _folders.Withdraw(FOLDER);
         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<VaultFolderException>();
         await FolderHost.DisposeAsync(source);

         UnsentVault unsent = (await _host.Vaults.GetUnsentAsync(send: false)).Left.Should().ContainSingle().Subject;
         _ = unsent.FolderName.Should().Be(InMemoryVaultFolders.FolderName);
         _ = unsent.Reason.Should().Be(Strings.Error_FolderAccessLost);
         _ = (await _host.Vaults.GetUnsentAsync(send: true)).Left.Should().Equal(unsent);

         _folders.Grant(OTHER_FOLDER);
         _folders.CorruptCreate = true;
         Func<Task> moving = () => _host.Vaults.MoveUnsentAsync(unsent.Id, OTHER_FOLDER);
         _ = await moving.Should().ThrowAsync<VaultFolderException>();
         _ = _host.State.PrivateEdits.Should().Equal("new");

         _folders.CorruptCreate = false;
         _ = (await _host.Vaults.MoveUnsentAsync(unsent.Id, OTHER_FOLDER)).Should().Be(_moved());
         _ = TestVault.EditsOf(_folders.Peek(VAULT, OTHER_FOLDER)).Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();
         _ = (await _host.Vaults.GetUnsentAsync(send: false)).Left.Should().BeEmpty();
         _ = (await _host.Vaults.MoveUnsentAsync(unsent.Id, OTHER_FOLDER)).Should().Be(_nothingMoved, "there is nothing left to move");
      }

      [TestMethod]
      /*
       * Folders the app no longer uses lose their access once, when it starts: not those of
       * the settings nor of a private copy, and not a folder picked later.
       */
      public async Task Case14_FirstCheck_GivesBackUnusedGrantsOnly()
      {
         AppServices.Paths = new FakeAppPaths(OTHER_FOLDER);
         await _saveThenGetKilledAsync("new");

         _ = await _host.Vaults.GetUnsentAsync(send: false);
         _ = _folders.Kept.Should().BeEquivalentTo(FOLDER, OTHER_FOLDER);

         _ = await _host.Vaults.GetUnsentAsync(send: true);
         _ = _folders.Calls.Count(static call => call == "KeepOnly").Should().Be(1);
      }

      [TestMethod]
      /*
       * What the start of the app sends by itself is told when the user has to know: a vault
       * put back, a conflict copy. Not an ordinary write.
       */
      public async Task Case15_Unsent_SentAtTheStart_IsOnlyToldWhenNeeded()
      {
         await _saveThenGetKilledAsync("new");
         _ = (await _host.Vaults.GetUnsentAsync(send: true)).News.Should().BeEmpty();
         _ = _host.EditsIn().Should().Be("new");

         await _saveThenGetKilledAsync("newer");
         _host.RemoveElsewhere();
         _ = (await _host.Vaults.GetUnsentAsync(send: true)).News.Should().Equal(Strings.Login_WriteBackRestored);

         await _saveThenGetKilledAsync("newest");
         _host.EditElsewhere("theirs");
         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);
         _ = report.News.Should().Equal(Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL));
         _ = report.Left.Should().BeEmpty();
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The record of a private copy cannot be read: nobody knows its folder any more, and
       * the user picks one. Without a vault next to it, there is nothing to keep.
       */
      public async Task Case16_UnreadableRecord_WithAVault_WaitsForAFolder()
      {
         await _saveThenGetKilledAsync("new");
         WorkingCopy copy = _host.PrivateCopies.Should().ContainSingle().Subject;
         File.WriteAllText(Path.Join(Path.GetDirectoryName(copy.VaultPath), "origin.json"), "{ cut");

         UnsentVault unsent = (await _host.Vaults.GetUnsentAsync(send: true)).Left.Should().ContainSingle().Subject;
         _ = unsent.FolderName.Should().Be("?");

         _folders.Grant(OTHER_FOLDER);
         _ = (await _host.Vaults.MoveUnsentAsync(unsent.Id, OTHER_FOLDER)).Should().Be(_moved());
         _ = TestVault.EditsOf(_folders.Peek(VAULT, OTHER_FOLDER)).Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();

         await _saveThenGetKilledAsync("new");
         copy = _host.PrivateCopies.Should().ContainSingle().Subject;
         File.WriteAllText(Path.Join(Path.GetDirectoryName(copy.VaultPath), "origin.json"), "{ cut");
         File.Delete(copy.VaultPath);
         _ = (await _host.Vaults.GetUnsentAsync(send: true)).Left.Should().BeEmpty();
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The folder is full, and the sessions change nothing: they only make the activity log
       * longer. The vault opens and closes without a word, and each session goes on from the
       * log that waits on the device, even when the app was stopped, or a login given up. All
       * of it is sent once the folder has room; nothing unfinished stays there meanwhile.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case17_FullFolderWithoutEdits_IsNotTold_AndKeepsOneCopy(bool isKilled)
      {
         _folders.CutCreateAt = 40;
         byte[] last = [];
         foreach (int session in Enumerable.Range(1, 3))
         {
            IVaultSource source = await _host.OpenAsync();
            _ = _host.LastCheckout.Should().Be(VaultCheckoutResult.Fresh);
            last = _host.Save(source, "old", auditRows: 1 + session);
            if (isKilled)
            {
               _folders.Once("Create", () => _folders.KillAt = (_folders.Calls.Count, KillMoment.Halfway));
               Func<Task> closing = () => FolderHost.CloseAsync(source);
               _ = await closing.Should().ThrowAsync<ProcessKilledException>();
               _host.Restart();
            }
            else
            {
               _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Skipped);
            }

            await FolderHost.DisposeAsync(await _host.OpenAsync());
            _ = _host.PrivateCopies.Should().ContainSingle();
            _ = _folders.NamesIn().Should().Equal(VAULT);
         }

         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);
         _ = report.Left.Should().BeEmpty();
         _ = report.News.Should().BeEmpty();

         _folders.CutCreateAt = null;
         _host.Restart();
         _ = await _host.Vaults.GetUnsentAsync(send: true);
         _ = _folders.Peek(VAULT).Should().Equal(last);
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A vault that is missing from the folder, but whose last changes are on the device,
       * would be back as soon as it is opened: creating another one with its name would mix
       * them up. So would a vault whose last write was interrupted, whatever it was writing.
       */
      public async Task Case18_Exists_CountsTheChangesNotSentYet()
      {
         _ = (await _host.ExistsAsync()).Should().BeTrue();
         _ = (await _host.ExistsAsync("absent.pku")).Should().BeFalse();

         await _saveThenGetKilledAsync("new");
         _host.RemoveElsewhere();
         _ = (await _host.ExistsAsync()).Should().BeTrue();

         _ = await _host.Vaults.GetUnsentAsync(send: true);
         _host.RemoveElsewhere();
         _ = (await _host.ExistsAsync()).Should().BeFalse();

         _folders.Put(VAULT, TestVault.Build("old"));
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "old", auditRows: 5);
         _folders.Once("Rename", () => _folders.KillAt = (_folders.Calls.Count, KillMoment.After));
         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();
         foreach (string name in _folders.NamesIn())
         {
            _folders.Remove(name);
         }

         _ = (await _host.ExistsAsync()).Should().BeTrue();
         source = await _host.OpenAsync();
         _ = FolderHost.EditsOpen(source).Should().Be("old");
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * A folder can take seconds to answer: whatever the app asks, even when nothing else is
       * waiting, the thread that asked never waits for it.
       */
      public async Task Case19_FolderCalls_LeaveTheCallersThread()
      {
         IVaultSource open = await _host.OpenAsync();
         _ = _host.Save(open, "new");
         List<Exception> failures = [];
         Thread ui = new(() =>
         {
            _folders.UiThread = Thread.CurrentThread;
            foreach (Func<Task> operation in (Func<Task>[])
            [
               () => _host.Vaults.GetFolderLabelAsync(FOLDER),
               () => _host.ExistsAsync(),
               () => _host.Vaults.ListVaultsAsync(FOLDER),
               () => _host.Vaults.CheckFolderAsync(FOLDER),
               () => _host.Vaults.AddAsync(FOLDER, "added.pku", TestVault.Build("added")),
               () => _host.Vaults.GetUnsentAsync(send: true),
               () => open.WriteBackAsync(),
               () => open.RenameAsync("renamed.pku"),
               () => FolderHost.CloseAsync(open),
               () => _host.OpenAsync("added.pku"),
            ])
            {
               try
               {
                  operation().GetAwaiter().GetResult();
               }
               catch (Exception ex)
               {
                  failures.Add(ex);
               }
            }
         });
         ui.Start();
         ui.Join();

         _ = failures.Should().BeEmpty();
         _ = _folders.NamesIn().Should().Equal("added.pku", "renamed.pku");
         _ = _host.EditsIn("renamed.pku").Should().Be("new");
      }

      [TestMethod]
      /*
       * The folder refused a step of the last save, and the user deletes the vault: what that
       * save left behind goes too. A complete unfinished file would bring the vault back.
       */
      [DataRow("Rename vault.pku ", false)]
      [DataRow("Rename vault (new ", false)]
      [DataRow("Sync ", false)]
      [DataRow("Delete ", true)]
      public async Task Case20_Delete_AfterARefusedStep_LeavesNothingBehind(string refused, bool isSaved)
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _folders.RefuseOnce(refused);

         Task saving = FolderHost.WriteBackAsync(source);
         _ = await Task.WhenAny(saving);
         _ = saving.IsCompletedSuccessfully.Should().Be(isSaved);
         _ = _folders.NamesIn().Should().Contain(static name => name != VAULT);

         _ = (await _host.DeleteAsync(source)).Should().BeTrue();
         await FolderHost.DisposeAsync(source);

         _ = _folders.NamesIn().Should().BeEmpty();
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A vault is open, with changes the folder does not have yet. Its private copy is the
       * file Core works on: what deals with the copies of earlier sessions leaves it alone.
       */
      public async Task Case21_Unsent_NeverTouchesTheCopyOfAnOpenVault()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         string id = _host.PrivateCopies.Should().ContainSingle().Subject.Id;

         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);
         _ = report.Left.Should().BeEmpty();
         _ = report.News.Should().BeEmpty();
         _ = (await _host.Vaults.MoveUnsentAsync(id, FOLDER)).Should().Be(_nothingMoved);

         _ = FolderHost.EditsOpen(source).Should().Be("new");
         _ = _host.EditsIn().Should().Be("old", "sending it is up to the session");
         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Written);
         _ = _host.EditsIn().Should().Be("new");
      }

      [TestMethod]
      /*
       * Another device changed the vault: the session goes on in a conflict copy. Its last
       * changes then go to another folder, where that name would mean nothing.
       */
      public async Task Case22_Unsent_AfterAConflict_IsMovedUnderItsOwnName()
      {
         IVaultSource source = await _host.OpenAsync();
         _host.EditElsewhere("theirs");
         _ = _host.Save(source, "mine");
         _ = (await FolderHost.WriteBackAsync(source)).Should().Be(VaultWriteBackResult.Conflict);
         _ = _host.EditsIn(CONFLICT).Should().Be("mine");
         _ = _host.Save(source, "mine, later");
         _folders.Withdraw(FOLDER);
         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<VaultFolderException>();
         await FolderHost.DisposeAsync(source);

         _folders.Grant(OTHER_FOLDER);
         UnsentVault unsent = (await _host.Vaults.GetUnsentAsync(send: false)).Left.Should().ContainSingle().Subject;
         _ = (await _host.Vaults.MoveUnsentAsync(unsent.Id, OTHER_FOLDER)).Should().Be(_moved());

         _ = _folders.NamesIn(OTHER_FOLDER).Should().Equal(VAULT);
         _ = TestVault.EditsOf(_folders.Peek(VAULT, OTHER_FOLDER)).Should().Be("mine, later");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The access to the folder was lost, and the user picks that same folder again: the
       * private copy still knows what it holds there, and is not mistaken for another vault.
       */
      public async Task Case23_Unsent_SameFolderPickedAgain_IsNotAConflict()
      {
         string id = await _saveThenLoseTheFolderAsync("new");
         _folders.Grant(FOLDER);

         _ = (await _host.Vaults.MoveUnsentAsync(id, FOLDER)).Should().Be(_nothingMoved, "it is where it was");

         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _host.EditsIn().Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The folder the user picks instead already has a vault of that name: both stay there,
       * and the user is told.
       */
      public async Task Case24_Unsent_MovedNextToAnotherVaultOfThatName_KeepsBoth()
      {
         string id = await _saveThenLoseTheFolderAsync("new");
         _folders.Put(VAULT, TestVault.Build("other"), OTHER_FOLDER);

         _ = (await _host.Vaults.MoveUnsentAsync(id, OTHER_FOLDER)).Should().Be(
            _moved(Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL)));

         _ = _folders.NamesIn(OTHER_FOLDER).Should().Equal(CONFLICT, VAULT);
         _ = TestVault.EditsOf(_folders.Peek(CONFLICT, OTHER_FOLDER)).Should().Be("new");
         _ = TestVault.EditsOf(_folders.Peek(VAULT, OTHER_FOLDER)).Should().Be("other");
      }

      [TestMethod]
      /*
       * Two vaults wait, and a file of the first folder is too big for the memory of this
       * device: the other one is sent all the same.
       */
      public async Task Case25_Unsent_OneFailure_DoesNotStopTheOthers()
      {
         await _saveThenGetKilledAsync("new");
         IVaultSource second = await _host.CreateAsync("second.pku");
         _ = _host.Save(second, "second");
         _folders.KillAt = (_folders.Calls.Count + 1, KillMoment.Before);
         Func<Task> closing = () => FolderHost.CloseAsync(second);
         _ = await closing.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();
         _folders.BeforeCall = call =>
         {
            if (_folders.Calls[call - 1] == $"Read {VAULT}")
            {
               throw new InsufficientMemoryException();
            }
         };

         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);

         _ = report.Left.Should().ContainSingle();
         _ = _host.EditsIn("second.pku").Should().Be("second");
         _ = _host.State.PrivateEdits.Should().Equal("new");
      }

      [TestMethod]
      /*
       * The app was stopped once the folder had the last changes, then the vault was removed
       * from it. The session is over: it stays removed, and the user is told.
       */
      public async Task Case26_Unsent_RemovedSinceItsLastWrite_IsToldAndNotPutBack()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _ = await FolderHost.WriteBackAsync(source);
         _host.Restart();
         _host.RemoveElsewhere();

         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);

         _ = report.News.Should().Equal(Strings.Login_WriteBackSourceMissing);
         _ = report.Left.Should().BeEmpty();
         _ = _folders.NamesIn().Should().BeEmpty();
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The app was stopped while its session was in a conflict copy, and the user opens that
       * very file: its last changes are in it, there is nothing to look for elsewhere. The
       * vault itself is the other device's: opening it says nothing of them.
       */
      public async Task Case27_Open_TheConflictCopyOfAnInterruptedSession_JustRecoversIt()
      {
         IVaultSource source = await _host.OpenAsync();
         _host.EditElsewhere("theirs");
         _ = _host.Save(source, "mine");
         _ = await FolderHost.WriteBackAsync(source);
         _ = _host.Save(source, "mine, later");
         _host.Restart();

         IVaultSource theirs = await _host.OpenAsync();
         _ = _host.LastCheckout.Should().Be(VaultCheckoutResult.Fresh);
         _ = FolderHost.EditsOpen(theirs).Should().Be("theirs");
         _ = _host.EditsIn(CONFLICT).Should().Be("mine");
         await FolderHost.DisposeAsync(theirs);

         source = await _host.OpenAsync(CONFLICT);

         _ = _host.LastCheckout.Should().Be(VaultCheckoutResult.RecoveredLocalChanges);
         _ = source.ConflictLabel.Should().BeNull();
         _ = FolderHost.EditsOpen(source).Should().Be("mine, later");
         _ = _folders.NamesIn().Should().Equal(CONFLICT, VAULT);
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * The vault was damaged while the changes of an interrupted session waited: they go
       * next to it, then the opening fails. What the user has to know is still there to read.
       */
      public async Task Case28_Open_FailingAfterAConflictCopy_StillTellsWhereItIs()
      {
         await _saveThenGetKilledAsync("new");
         _folders.Put(VAULT, TestVault.Damage(_folders.Peek(VAULT)!));
         IVaultSource source = await _host.Vaults.OpenAsync(_host.Vaults.Locate(FOLDER, VAULT));

         Func<Task> opening = () => AppServices.Session.RunSourceOperationAsync(() => source.CheckoutAsync());
         _ = await opening.Should().ThrowAsync<CorruptedSourceException>();

         _ = source.ConflictLabel.Should().Be(CONFLICT_LABEL);
         _ = _host.EditsIn(CONFLICT).Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * The user renames or deletes the vault they have open. The folder holds another
       * version since: it is not the one they mean, and it keeps its name.
       */
      public async Task Case29_Rename_RefusesAVaultChangedElsewhere()
      {
         IVaultSource source = await _host.OpenAsync();
         _host.EditElsewhere("theirs");

         _ = (await FolderHost.RenameAsync(source, "renamed.pku")).Should().BeFalse();

         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = source.DisplayName.Should().Be(VAULT);
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * The new name is given, only its sync is refused: the vault has it all the same, and
       * the session follows.
       */
      public async Task Case30_RefusedSync_DoesNotUndoARename()
      {
         IVaultSource source = await _host.OpenAsync();
         _folders.RefuseOnce("Sync");

         _ = (await FolderHost.RenameAsync(source, "renamed.pku")).Should().BeTrue();

         _ = _folders.NamesIn().Should().Equal("renamed.pku");
         _ = source.DisplayName.Should().Be("renamed.pku");
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * An unfinished write of the vault, maybe of another device, is complete: it would
       * stand for the vault once that one is deleted. It goes first, or nothing does. That
       * device may delete it just then: gone is gone.
       */
      public async Task Case31_Delete_TakesTheUnfinishedWritesFirst()
      {
         _folders.Put(PART, TestVault.Build("part"));
         IVaultSource source = await _host.OpenAsync();
         _folders.RefuseOnce($"Delete {PART}");
         Func<Task> deletion = () => _host.DeleteAsync(source);
         _ = await deletion.Should().ThrowAsync<VaultFolderException>();
         await FolderHost.DisposeAsync(source);
         _ = _folders.NamesIn().Should().Equal(PART, VAULT);

         source = await _host.OpenAsync();
         _folders.Once($"Delete {PART}", () => _folders.Remove(PART));
         _ = (await _host.DeleteAsync(source)).Should().BeTrue();
         await FolderHost.DisposeAsync(source);

         _ = _folders.NamesIn().Should().BeEmpty();
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * A folder just picked must also delete what it is asked to, and never let a rename
       * take the place of a file: a save relies on both.
       */
      public async Task Case32_CheckFolder_RefusesAFolderThatLosesFilesOrKeepsThem()
      {
         Func<Task> check = () => _host.Vaults.CheckFolderAsync(FOLDER);

         _folders.RenameReplaces = true;
         _ = await check.Should().ThrowAsync<VaultFolderException>();
         _ = _folders.NamesIn().Should().Equal(VAULT);

         _folders.RenameReplaces = false;
         _folders.RefuseDelete = true;
         _ = await check.Should().ThrowAsync<VaultFolderException>();
      }

      [TestMethod]
      /*
       * Someone takes one of the two names while the vault is being added: theirs stays,
       * and nothing of ours does. A refused sync changes nothing.
       */
      public async Task Case33_Add_WhileSomeoneTakesTheName_LeavesTheirs()
      {
         byte[] vault = TestVault.Build("added"), theirs = TestVault.Build("theirs");
         string part = "added (new 2026-12-23 12-00-00).part";

         _folders.Once("Rename", () => _folders.Put("added.pku", theirs));
         _ = (await _host.Vaults.AddAsync(FOLDER, "added.pku", vault)).Should().BeFalse();
         _ = _folders.NamesIn().Should().Equal("added.pku", VAULT);
         _ = _folders.Peek("added.pku").Should().Equal(theirs);

         _folders.Remove("added.pku");
         _folders.Once("Create", () => _folders.Put(part, theirs));
         Func<Task> adding = () => _host.Vaults.AddAsync(FOLDER, "added.pku", vault);
         _ = await adding.Should().ThrowAsync<VaultFolderException>();
         _ = _folders.NamesIn().Should().Equal(part, VAULT);

         _folders.RefuseOnce("Sync");
         _ = (await _host.Vaults.AddAsync(FOLDER, "added.pku", vault)).Should().BeTrue();
         _ = _folders.Peek("added.pku").Should().Equal(vault);
      }

      [TestMethod]
      /*
       * The device refuses the private copy: the vault does not open, and its folder is only
       * read. A private copy that cannot be deleted at the end is no failure, and goes at the
       * next start.
       */
      public async Task Case34_PrivateDirectoryThatFails_ChangesNothingInTheFolder()
      {
         using FileStream notADirectory = File.Create(Path.GetTempFileName(), bufferSize: 1, FileOptions.DeleteOnClose);
         FolderVaults vaults = new(_folders, notADirectory.Name, _host.Time);
         IVaultSource refused = await vaults.OpenAsync(vaults.Locate(FOLDER, VAULT));
         Func<Task> opening = () => AppServices.Session.RunSourceOperationAsync(() => refused.CheckoutAsync());
         _ = await opening.Should().ThrowAsync<IOException>();
         _ = _folders.Calls.Should().OnlyContain(static call => call == "List" || call.StartsWith("Read") || call == "GetDisplayName");

         IVaultSource source = await _host.OpenAsync();
         _ = await FolderHost.WriteBackAsync(source);
         File.Delete(source.WorkingPath);
         _ = Directory.CreateDirectory(source.WorkingPath);
         await FolderHost.DisposeAsync(source);
         _ = _host.PrivateCopies.Should().ContainSingle();

         Directory.Delete(source.WorkingPath);
         _host.Restart();
         _ = await _host.Vaults.GetUnsentAsync(send: true);
         _ = _host.PrivateCopies.Should().BeEmpty();
         _ = _host.EditsIn().Should().Be("old");
      }

      [TestMethod]
      /*
       * The changes cannot go to the other folder either: it refuses, the vault it already
       * has is too big for the memory of this device, or it is full. Nothing has moved, and
       * the first folder gets them once it answers again.
       */
      [DataRow("refusal")]
      [DataRow("memory")]
      [DataRow("full folder")]
      public async Task Case35_Unsent_FailedMove_ChangesNothing(string failure)
      {
         string id = await _saveThenLoseTheFolderAsync("new");
         _folders.Put(VAULT, TestVault.Build("other"), OTHER_FOLDER);
         _folders.CutCreateAt = failure == "full folder" ? 40 : null;
         _folders.BeforeCall = call =>
         {
            if (_folders.CutCreateAt is null && _folders.Calls[call - 1] == $"Read {VAULT}")
            {
               throw failure == "memory" ? new InsufficientMemoryException() : new VaultFolderException();
            }
         };
         Func<Task> moving = () => _host.Vaults.MoveUnsentAsync(id, OTHER_FOLDER);
         _ = await moving.Should().ThrowAsync<Exception>();
         _folders.BeforeCall = null;
         _folders.CutCreateAt = null;
         _folders.Grant(FOLDER);

         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);

         _ = report.Left.Should().BeEmpty();
         _ = report.News.Should().BeEmpty();
         _ = _host.EditsIn().Should().Be("new");
         _ = _folders.NamesIn(OTHER_FOLDER).Should().Equal(VAULT);
         _ = TestVault.EditsOf(_folders.Peek(VAULT, OTHER_FOLDER)).Should().Be("other");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The private copy of an open vault is gone: the end of the session fails, but nothing
       * is left that a folder could be sent.
       */
      public async Task Case36_Unsent_WithoutItsPrivateCopy_IsNotListed()
      {
         IVaultSource source = await _host.OpenAsync();
         File.Delete(source.WorkingPath);

         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<IOException>();
         await FolderHost.DisposeAsync(source);

         _ = (await _host.Vaults.GetUnsentAsync(send: false)).Left.Should().BeEmpty();
         _ = _host.EditsIn().Should().Be("old");
      }

      [TestMethod]
      /*
       * The activity log of an earlier session waits on the device, and the system still holds
       * a file of its copy when the next session goes on from it. The vault opens all the
       * same, and what is left of that copy goes later.
       */
      public async Task Case37_Open_FromACopyThatCannotBeDeleted_Works()
      {
         _folders.CutCreateAt = 0;
         IVaultSource source = await _host.OpenAsync();
         byte[] saved = _host.Save(source, "old", auditRows: 5);
         _ = await FolderHost.CloseAsync(source);
         string held = $"{_host.PrivateCopies.Should().ContainSingle().Subject.VaultPath}.lock";
         _ = Directory.CreateDirectory(held);
         _folders.CutCreateAt = null;
         _folders.RefuseOnce("Create");

         source = await _host.OpenAsync();
         _ = File.ReadAllBytes(source.WorkingPath).Should().Equal(saved);
         _ = _host.PrivateCopies.Should().HaveCount(2);
         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Written);

         Directory.Delete(held);
         _ = (await _host.Vaults.GetUnsentAsync(send: true)).Left.Should().BeEmpty();
         _ = _host.PrivateCopies.Should().BeEmpty();
         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _folders.Peek(VAULT).Should().Equal(saved);
      }

      [TestMethod]
      /*
       * The folder fails while it renames the vault, before or after the name has changed: the
       * session goes on, and its next write finds the vault under the name it has.
       */
      [DataRow(VAULT)]
      [DataRow("renamed.pku")]
      public async Task Case38_FailedRename_TheNextWriteFindsTheVault(string name)
      {
         IVaultSource source = await _host.OpenAsync();
         _folders.Once("Rename", () =>
         {
            byte[] vault = _folders.Peek(VAULT)!;
            _folders.Remove(VAULT);
            _folders.Put(name, vault);
            _folders.RefuseAt = _folders.Calls.Count;
         });
         Func<Task> renaming = () => FolderHost.RenameAsync(source, "renamed.pku");
         _ = await renaming.Should().ThrowAsync<VaultFolderException>();

         _ = _host.Save(source, "new");
         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Written);

         _ = source.DisplayName.Should().Be(name);
         _ = _folders.NamesIn().Should().Equal(name);
         _ = _host.EditsIn(name).Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The app was stopped as it wrote a longer activity log, and at the next opening the
       * folder does not let it finish at once. The vault opens from the folder. What was in
       * progress stays noted: the unfinished file goes once the folder answers.
       */
      public async Task Case39_Open_WhileAnInterruptedWriteCannotBeFinished_KeepsItNoted()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "old", auditRows: 5);
         _folders.Once("Create", () => _folders.KillAt = (_folders.Calls.Count, KillMoment.Halfway));
         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();
         int looks = 0;
         _folders.BeforeCall = call => _folders.RefuseAt = _folders.Calls[call - 1] == "List" && ++looks <= 2 ? call : null;

         source = await _host.OpenAsync();
         _ = File.ReadAllBytes(source.WorkingPath).Should().Equal(_folders.Peek(VAULT));
         _ = await FolderHost.CloseAsync(source);
         _ = _folders.NamesIn().Should().HaveCount(2);

         _ = await _host.Vaults.GetUnsentAsync(send: true);
         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The activity log of an earlier session waits on the device, and another device opens
       * the vault at the very moment this one does: the log of the folder is not the
       * beginning of ours any more. The session starts from the folder's: the lines that
       * waited are lost, no change is.
       */
      public async Task Case40_Open_WhileTheVaultIsOpenedElsewhere_StartsFromTheFolder()
      {
         _folders.CutCreateAt = 0;
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "old", auditRows: 5);
         _ = await FolderHost.CloseAsync(source);
         byte[] theirs = TestVault.Build("old", auditRows: 9);
         _folders.Once("Create", () => _folders.Put(VAULT, theirs));

         source = await _host.OpenAsync();

         _ = File.ReadAllBytes(source.WorkingPath).Should().Equal(theirs);
         await FolderHost.DisposeAsync(source);
      }

      [TestMethod]
      /*
       * Another device changes the vault after this session has saved, and from what it
       * saved: theirs has our changes, and stays alone. The user expects their own version
       * there, so they are told, once. A session that only opened the vault says nothing.
       */
      [DataRow(true)]
      [DataRow(false)]
      public async Task Case41_ChangedElsewhereDuringTheSession_IsToldOnceAfterASave(bool hasSaved)
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, hasSaved ? "new" : "old", auditRows: 5);
         if (hasSaved)
         {
            _ = (await FolderHost.WriteBackAsync(source)).Should().Be(VaultWriteBackResult.Written);
         }

         _host.EditElsewhere("theirs");

         _ = (await FolderHost.WriteBackAsync(source)).Should().Be(hasSaved ? VaultWriteBackResult.SourceChanged : VaultWriteBackResult.Skipped);
         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Skipped);
         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _host.EditsIn().Should().Be("theirs");
      }

      [TestMethod]
      /*
       * The last changes are only on this device, and its storage damages them: nobody can
       * read them any more. Whatever looks at them first tells the user, and the vault of the
       * folder still opens. An opening that fails, in the folder or in Core, only says why: the
       * next one tells the rest. The record beside them can be damaged too.
       */
      [DataRow("at the start", false)]
      [DataRow("at the start", true)]
      [DataRow("at an opening", false)]
      [DataRow("after an opening that fails", false)]
      [DataRow("after an opening that Core refuses", false)]
      [DataRow("when moved", false)]
      [DataRow("when moved", true)]
      public async Task Case42_DamagedPrivateCopy_IsToldAndNeverBlocksTheVault(string found, bool isRecordDamaged)
      {
         await _saveThenGetKilledAsync("new");
         WorkingCopy copy = _host.PrivateCopies.Should().ContainSingle().Subject;
         File.WriteAllBytes(copy.VaultPath, TestVault.Damage(copy.ReadVault()!));
         if (isRecordDamaged)
         {
            File.WriteAllText(Path.Join(Path.GetDirectoryName(copy.VaultPath), "origin.json"), "{ cut");
         }

         _folders.Grant(OTHER_FOLDER);
         if (found == "after an opening that fails")
         {
            _folders.Once("GetDisplayName", () => _folders.Offline = true);
            Func<Task> opening = () => _host.OpenAsync();
            _ = await opening.Should().ThrowAsync<VaultFolderException>();
            _folders.Offline = false;
         }

         if (found == "after an opening that Core refuses")
         {
            await FolderHost.DisposeAsync(await _host.OpenAsync());
         }

         if (found.Contains("an opening"))
         {
            IVaultSource source = await _host.OpenAsync();
            _ = _host.LastCheckout.Should().Be(VaultCheckoutResult.LocalChangesLost);
            _ = FolderHost.EditsOpen(source).Should().Be("old");
            _ = await FolderHost.CloseAsync(source);
         }
         else
         {
            string news = found == "when moved"
               ? (await _host.Vaults.MoveUnsentAsync(copy.Id, OTHER_FOLDER)).News
               : (await _host.Vaults.GetUnsentAsync(send: true)).News.Should().ContainSingle().Subject;
            _ = news.Should().Be(Strings.Login_WorkingCopyDamaged);
         }

         _ = _host.PrivateCopies.Should().BeEmpty();
         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _folders.NamesIn(OTHER_FOLDER).Should().BeEmpty();
         _ = _host.EditsIn().Should().Be("old");
      }

      [TestMethod]
      /*
       * The vault is missing, and unfinished writes of it are there: the newest complete one
       * stands for it. Only a few are read, since a forged one can take seconds.
       */
      public async Task Case43_ManyUnfinishedWrites_OnlyTheNewestAreRead()
      {
         _folders.Remove(VAULT);
         _folders.Put(PART, TestVault.Build("part"));
         string[] newer = [.. Enumerable.Range(1, 3).Select(static second => $"vault (new 2026-12-23 09-00-0{second}).part")];
         foreach (string name in newer)
         {
            _folders.Put(name, TestVault.Damage(TestVault.Build("damaged")));
         }

         _ = (await _host.ExistsAsync()).Should().BeFalse();
         _ = _folders.Calls.Should().Equal(["List", .. newer.Reverse().Select(static name => $"Read {name}")]);

         _folders.Remove(newer[0]);
         _ = (await _host.ExistsAsync()).Should().BeTrue();
      }

      [TestMethod]
      /*
       * Someone gives the new name to another vault at the very moment of the rename: ours
       * keeps its own. The session has forgotten the new name, even once ours is removed.
       */
      public async Task Case44_Rename_RefusedAtTheLastMoment_ForgetsTheNewName()
      {
         IVaultSource source = await _host.OpenAsync();
         _folders.Once($"Rename {VAULT} >", () => _folders.Put("renamed.pku", TestVault.Build("other")));
         _ = (await FolderHost.RenameAsync(source, "renamed.pku")).Should().BeFalse();

         _host.RemoveElsewhere();
         _ = _host.Save(source, "new");
         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Restored);

         _ = _folders.NamesIn().Should().Equal("renamed.pku", VAULT);
         _ = _host.EditsIn().Should().Be("new");
         _ = _host.EditsIn("renamed.pku").Should().Be("other");
      }

      [TestMethod]
      /*
       * The other folder has the whole vault, but cannot promise that it would survive a power
       * cut: the move fails, and the private copy stays. That vault stays too, and the next
       * try finds it there: no second one is made.
       */
      public async Task Case45_Unsent_MoveThatCannotBeSynced_WorksTheNextTime()
      {
         string id = await _saveThenLoseTheFolderAsync("new");
         _folders.Grant(OTHER_FOLDER);
         _folders.RefuseOnce("Sync");
         Func<Task> moving = () => _host.Vaults.MoveUnsentAsync(id, OTHER_FOLDER);
         _ = await moving.Should().ThrowAsync<VaultFolderException>();
         _ = _host.PrivateCopies.Should().ContainSingle().Which.Record!.Folder.Should().Be(FOLDER);

         _ = (await _host.Vaults.MoveUnsentAsync(id, OTHER_FOLDER)).Should().Be(_moved());

         _ = _folders.NamesIn(OTHER_FOLDER).Should().Equal(VAULT);
         _ = TestVault.EditsOf(_folders.Peek(VAULT, OTHER_FOLDER)).Should().Be("new");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Only lines of the activity log were being written when the app was stopped, and another
       * vault takes the place of ours. The next start puts the file that waits next to it, and
       * is stopped right then: the start after that still tells where our version is.
       */
      public async Task Case46_ConflictCopyNamedThenKilled_IsStillTold()
      {
         await _saveThenGetKilledBeforeTheSwapAsync("old", auditRows: 5);
         _folders.Put(VAULT, TestVault.Build("other"));
         _folders.Once("Rename", () => _folders.KillAt = (_folders.Calls.Count, KillMoment.After));
         Func<Task> starting = () => _host.Vaults.GetUnsentAsync(send: true);
         _ = await starting.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();

         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);

         _ = report.News.Should().Equal(Strings.Format(nameof(Strings.Login_WriteBackConflict), CONFLICT_LABEL));
         _ = _folders.NamesIn().Should().Equal(CONFLICT, VAULT);
         _ = _host.EditsIn(CONFLICT).Should().Be("old");
         _ = _host.EditsIn().Should().Be("other");
      }

      [TestMethod]
      /*
       * The folder stops answering as it receives new lines of the activity log, and another
       * vault takes the name of ours. The user then deletes their vault: the file that has its
       * name is not the one they mean, so they are told that it was not deleted, and which file
       * theirs is now.
       */
      public async Task Case47_Delete_OnceAnotherVaultTookTheName_IsRefused()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "old", auditRows: 5);
         _folders.Once("Rename", () => _folders.Offline = true);
         _ = (await FolderHost.WriteBackAsync(source)).Should().Be(VaultWriteBackResult.Skipped);
         _folders.Offline = false;
         _folders.Put(VAULT, TestVault.Build("other"));

         _ = (await _host.DeleteAsync(source)).Should().BeFalse();

         _ = source.ConflictLabel.Should().Be(CONFLICT_LABEL);
         _ = source.TakeOtherLabel().Should().BeNull("the copy is ours");
         await FolderHost.DisposeAsync(source);
         _ = _folders.NamesIn().Should().Equal(CONFLICT, VAULT);
         _ = _host.EditsIn(CONFLICT).Should().Be("old");
         _ = _host.EditsIn().Should().Be("other");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The folder keeps the version that a save replaced, and another vault takes the name of
       * ours right after that save. The older version becomes a conflict copy: it does not get
       * the new name of the vault, or it would open in its place. The session then writes once
       * more, which puts the changes in that copy.
       */
      public async Task Case48_Rename_OnceAnotherVaultTookTheName_IsRefused()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _folders.RefuseDelete = true;
         _ = (await FolderHost.WriteBackAsync(source)).Should().Be(VaultWriteBackResult.Written);
         _folders.RefuseDelete = false;
         _folders.Put(VAULT, TestVault.Build("other"));

         _ = (await FolderHost.RenameAsync(source, "renamed.pku")).Should().BeFalse();

         _ = _folders.NamesIn().Should().Equal(CONFLICT, VAULT);
         _ = _host.EditsIn(CONFLICT).Should().Be("old");
         _ = _host.EditsIn().Should().Be("other");

         _ = (await FolderHost.CloseAsync(source)).Should().Be(VaultWriteBackResult.Conflict);
         _ = _folders.NamesIn().Should().Equal(CONFLICT, VAULT);
         _ = _host.EditsIn(CONFLICT).Should().Be("new");
         _ = _host.EditsIn().Should().Be("other");
      }

      [TestMethod]
      /*
       * The app is stopped once the new file is complete in the folder, then the storage of
       * the device damages the private copy. The changes are in that file: it becomes a
       * conflict copy, and the user is told its name together with the damage.
       */
      public async Task Case49_DamagedPrivateCopy_NamesTheFileThatHasTheChanges()
      {
         await _saveThenGetKilledBeforeTheSwapAsync("new");
         WorkingCopy copy = _host.PrivateCopies.Should().ContainSingle().Subject;
         File.WriteAllBytes(copy.VaultPath, TestVault.Damage(copy.ReadVault()!));

         UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);

         _ = report.News.Should().Equal(Strings.Format(nameof(Strings.Login_WorkingCopyDamagedWithConflict), CONFLICT_LABEL));
         _ = _folders.NamesIn().Should().Equal(CONFLICT, VAULT);
         _ = _host.EditsIn(CONFLICT).Should().Be("new");
         _ = _host.EditsIn().Should().Be("old");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Without a folder in the settings, which may have been unreadable, nobody knows what
       * the user still needs: every access stays.
       */
      public async Task Case50_NoFolderInTheSettings_KeepsEveryGrant()
      {
         _ = await _host.Vaults.GetUnsentAsync(send: true);

         _ = _folders.Calls.Should().NotContain("KeepOnly");
         _ = _folders.Kept.Should().BeNull();
      }

      [TestMethod]
      /*
       * While our version takes its name, a device changes the version it replaces, and
       * another one, which already has ours, saves over it. The version put aside becomes a
       * conflict copy: it is told once, as somebody else's, since the session goes on in the
       * vault itself.
       */
      public async Task Case51_OtherVersionPutAside_IsToldOnce()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _changeBothVersionsDuringTheSwap();

         _ = (await FolderHost.WriteBackAsync(source)).Should().Be(VaultWriteBackResult.SourceChanged, "the vault holds ours, then a change from elsewhere");

         _ = _folders.NamesIn().Should().Equal(CONFLICT, VAULT);
         _ = _host.EditsIn(CONFLICT).Should().Be("theirs");
         _ = _host.EditsIn().Should().Be("ours, then theirs");
         _ = source.ConflictLabel.Should().BeNull();
         _ = source.TakeOtherLabel().Should().Be(CONFLICT_LABEL);
         _ = source.TakeOtherLabel().Should().BeNull();

         _ = await FolderHost.WriteBackAsync(source);
         _ = source.TakeOtherLabel().Should().BeNull();
         await FolderHost.DisposeAsync(source);
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The same, and the app is stopped right after the other version got its name: nobody
       * was told. The next opening tells it, or the next start when the vault is not opened.
       */
      [DataRow(true)]
      [DataRow(false)]
      public async Task Case52_OtherVersionPutAsideThenKilled_IsStillTold(bool isOpened)
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _changeBothVersionsDuringTheSwap(
            next: () => _folders.Once("Rename vault (previous", () => _folders.KillAt = (_folders.Calls.Count, KillMoment.After)));
         Func<Task> writing = () => FolderHost.WriteBackAsync(source);
         _ = await writing.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();
         _ = _host.EditsIn(CONFLICT).Should().Be("theirs");

         if (isOpened)
         {
            source = await _host.OpenAsync();
            _ = source.TakeOtherLabel().Should().Be(CONFLICT_LABEL);
            _ = source.ConflictLabel.Should().BeNull();
            await FolderHost.DisposeAsync(source);
         }
         else
         {
            UnsentReport report = await _host.Vaults.GetUnsentAsync(send: true);
            _ = report.News.Should().Equal(Strings.Format(nameof(Strings.Login_OtherVersionKept), CONFLICT_LABEL));
            _ = report.Left.Should().BeEmpty();
         }

         _ = _host.EditsIn(CONFLICT).Should().Be("theirs");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The private copy is damaged, and the user sends it to another folder, which cannot take
       * it. Its own folder is tried once more, since a stopped write may have left the changes
       * there; then the copy is given up, instead of being listed for good. Nothing damaged is
       * ever sent.
       */
      [DataRow("answers")]
      [DataRow("lost the vault")]
      [DataRow("does not answer")]
      public async Task Case53_DamagedPrivateCopy_SentElsewhere_IsGivenUp(string folder)
      {
         await _saveThenGetKilledBeforeTheSwapAsync("new");
         WorkingCopy copy = _host.PrivateCopies.Should().ContainSingle().Subject;
         File.WriteAllBytes(copy.VaultPath, TestVault.Damage(copy.ReadVault()!));
         _folders.Grant(OTHER_FOLDER);
         switch (folder)
         {
            case "lost the vault":
               _folders.Remove(VAULT);
               break;
            case "does not answer":
               _folders.Withdraw(FOLDER);
               break;
            default:
               break;
         }

         MoveReport report = await _host.Vaults.MoveUnsentAsync(copy.Id, OTHER_FOLDER);

         _ = report.NewFolderName.Should().BeNull();
         _ = report.News.Should().Be(folder == "answers"
            ? Strings.Format(nameof(Strings.Login_WorkingCopyDamagedWithConflict), CONFLICT_LABEL)
            : Strings.Login_WorkingCopyDamaged);
         _ = _host.PrivateCopies.Should().BeEmpty();
         _ = _folders.NamesIn(OTHER_FOLDER).Should().BeEmpty();
         _folders.Grant(FOLDER);
         string[] versions = folder switch
         {
            "answers" => ["new", "old"],
            "lost the vault" => ["new"],
            _ => ["new", "old"],
         };
         _ = _folders.NamesIn().Select(name => _host.EditsIn(name)).Should().BeEquivalentTo(versions);
      }

      [TestMethod]
      /*
       * The app is stopped once it has put aside the version of another device, and nobody was
       * told. The folder is then lost, and the vault goes to another one: the other version did
       * not go with it, so the message names the folder that has it.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case54_Move_TellsTheVersionLeftInTheFormerFolder(bool isDamaged)
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _changeBothVersionsDuringTheSwap(
            next: () => _folders.Once("Rename vault (previous", () => _folders.KillAt = (_folders.Calls.Count, KillMoment.After)));
         Func<Task> writing = () => FolderHost.WriteBackAsync(source);
         _ = await writing.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();
         _folders.Withdraw(FOLDER);
         _folders.Grant(OTHER_FOLDER);
         WorkingCopy copy = _host.PrivateCopies.Should().ContainSingle().Subject;
         if (isDamaged)
         {
            File.WriteAllBytes(copy.VaultPath, TestVault.Damage(copy.ReadVault()!));
         }

         MoveReport report = await _host.Vaults.MoveUnsentAsync(copy.Id, OTHER_FOLDER);

         string other = Strings.Format(nameof(Strings.Login_OtherVersionKeptIn), CONFLICT_LABEL, InMemoryVaultFolders.FolderName);
         _ = report.Should().Be(isDamaged
            ? new MoveReport(NewFolderName: null, WriteBackText.Join(Strings.Login_WorkingCopyDamaged, other))
            : _moved(other));
         string[] moved = isDamaged ? [] : [VAULT];
         _ = _folders.NamesIn(OTHER_FOLDER).Should().Equal(moved);
         _ = _host.EditsIn(CONFLICT).Should().Be("theirs");
         _ = _host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * The version of another device was put aside, then the app was stopped, and the folder
       * still refuses the new lines of the activity log. The vault opens all the same, from the
       * private copy, whose record goes with it: the other version is told, since nothing else
       * will.
       */
      public async Task Case55_OpeningFromACopyThatWaits_TellsTheOtherVersion()
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         _changeBothVersionsDuringTheSwap();
         _ = await FolderHost.WriteBackAsync(source);

         // They undo their change: only the log has something to send from now on.
         _host.EditElsewhere("new");
         _ = await FolderHost.WriteBackAsync(source);
         _ = _host.Save(source, "new", auditRows: 5);
         _folders.ReadOnly = true;
         _ = await FolderHost.CloseAsync(source);
         _host.Restart();
         _ = _host.PrivateCopies.Should().ContainSingle().Which.Record!.SetAside.Should().Be(CONFLICT);

         source = await _host.OpenAsync();

         _ = source.TakeOtherLabel().Should().Be(CONFLICT_LABEL);
         _folders.ReadOnly = false;
         _ = await FolderHost.CloseAsync(source);
      }

      [TestMethod]
      /*
       * The private copy is still there when the folder is asked to delete the vault: Core
       * could not delete it. It may hold what the folder lacks, so both stay, even when the
       * copy cannot be read.
       */
      [DataRow(false)]
      [DataRow(true)]
      public async Task Case56_Delete_WhileTheCopyIsThere_KeepsBoth(bool isUnreadable)
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, "new");
         string path = source.WorkingPath;
         if (isUnreadable)
         {
            File.Delete(path);
            _ = Directory.CreateDirectory(path);
         }

         Func<Task> deleting = () => AppServices.Session.RunSourceOperationAsync(() => source.DeleteAsync());
         _ = await deleting.Should().ThrowAsync<Exception>();
         await FolderHost.DisposeAsync(source);

         _ = _folders.NamesIn().Should().Equal(VAULT);
         _ = _host.EditsIn().Should().Be("old");
         _ = _host.PrivateCopies.Should().ContainSingle();
         if (isUnreadable)
         {
            Directory.Delete(path);
         }
         else
         {
            _ = _host.State.PrivateEdits.Should().Equal("new");
            _ = (await _host.Vaults.GetUnsentAsync(send: false)).Left.Should().ContainSingle();
         }
      }

      [TestMethod]
      /*
       * Somebody else can have named the folders and the vault. A character that turns the text
       * around shows as its code in all that the user reads: where the vault is, the folder that
       * lacks it, the one that has it now and the one that keeps another version. The files keep
       * their names.
       */
      public async Task Case57_NamesThatTurnTheTextAround_ShowTheirCodes()
      {
         const string FILE = "a\u202Ecilbup.pku";
         const string SHOWN_FOLDER = "b[U+202E]a";
         const string SHOWN_OTHER = "d[U+202E]c";
         _folders.DisplayNames[FOLDER] = "b\u202Ea";
         _folders.DisplayNames[OTHER_FOLDER] = "d\u202Ec";
         _folders.Put(FILE, TestVault.Build("old"));
         _ = (await _host.Vaults.GetFolderLabelAsync(FOLDER)).Should().Be(SHOWN_FOLDER);
         IVaultSource source = await _host.OpenAsync(FILE);

         _ = source.DisplayName.Should().Be("a[U+202E]cilbup.pku");
         _ = source.Location.Should().Be($"{SHOWN_FOLDER} /\u200E a[U+202E]cilbup.pku");
         await FolderHost.DisposeAsync(source);

         string id = await _saveThenLoseTheFolderAsync("new", FILE);
         _folders.Grant(OTHER_FOLDER);

         _ = (await _host.Vaults.GetUnsentAsync(send: false)).Left.Should().ContainSingle().Which.FolderName.Should().Be(SHOWN_FOLDER);
         _ = (await _host.Vaults.MoveUnsentAsync(id, OTHER_FOLDER)).Should().Be(
            new MoveReport(SHOWN_OTHER, Strings.Format(nameof(Strings.Login_VaultMoved), SHOWN_OTHER)));
         _ = _folders.NamesIn(OTHER_FOLDER).Should().Equal(FILE);
         _ = WriteBackText.DescribeOther(CONFLICT_LABEL, "b\u202Ea").Should().Be(
            Strings.Format(nameof(Strings.Login_OtherVersionKeptIn), CONFLICT_LABEL, SHOWN_FOLDER));
      }

      /// <summary>What is told of a vault that is now in <see cref="OTHER_FOLDER"/>.</summary>
      private static MoveReport _moved(string news = "")
         => new(OTHER_NAME, WriteBackText.Join(Strings.Format(nameof(Strings.Login_VaultMoved), OTHER_NAME), news));

      /// <summary>
      /// Once our version has its name, one device changes the version it replaces, and another
      /// one saves over ours; then <paramref name="next"/> runs.
      /// </summary>
      private void _changeBothVersionsDuringTheSwap(Action? next = null)
         => _folders.Once($"Sync {VAULT}", () =>
         {
            string previous = _folders.NamesIn().Single(static name => name.Contains("previous", StringComparison.Ordinal));
            _host.OverwriteElsewhere("theirs", _folders.Peek(previous), previous);
            _host.EditElsewhere("ours, then theirs");
            next?.Invoke();
         });

      /// <summary>
      /// A session saves these <paramref name="edits"/>, and the app is stopped as it starts to
      /// send them. Then the app starts again.
      /// </summary>
      private async Task _saveThenGetKilledAsync(string edits, int auditRows = 1)
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, edits, auditRows);
         _folders.KillAt = (_folders.Calls.Count + 1, KillMoment.Before);
         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();
      }

      /// <summary>The same, but the app is stopped once the new file is complete, under its temporary name.</summary>
      private async Task _saveThenGetKilledBeforeTheSwapAsync(string edits, int auditRows = 1)
      {
         IVaultSource source = await _host.OpenAsync();
         _ = _host.Save(source, edits, auditRows);
         _folders.Once("Read vault (new ", () => _folders.KillAt = (_folders.Calls.Count, KillMoment.After));
         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<ProcessKilledException>();
         _host.Restart();
      }

      /// <summary>
      /// A session saves these <paramref name="edits"/>, but its folder can no longer be
      /// reached when it ends.
      /// </summary>
      /// <returns>The address of its private copy, for <see cref="FolderVaults.MoveUnsentAsync"/>.</returns>
      private async Task<string> _saveThenLoseTheFolderAsync(string edits, string fileName = VAULT)
      {
         IVaultSource source = await _host.OpenAsync(fileName);
         _ = _host.Save(source, edits);
         _folders.Withdraw(FOLDER);
         Func<Task> closing = () => FolderHost.CloseAsync(source);
         _ = await closing.Should().ThrowAsync<VaultFolderException>();
         await FolderHost.DisposeAsync(source);
         return (await _host.Vaults.GetUnsentAsync(send: false)).Left.Should().ContainSingle().Subject.Id;
      }
   }
}
