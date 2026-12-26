using System.Text;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Android can stop the app at any instant. Whatever it was writing then, the user's
   /// folder only holds complete vaults, and the next start puts the last changes there.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class FolderRecoveryTests
   {
      private const string VAULT = FolderHost.Vault;
      private const string PART = "vault (new 2026-12-23 12-00-00).part";
      private const string PREVIOUS = "vault (previous 2026-12-23 12-00-00).pku";
      private const string CONFLICT = "vault (conflict 2026-12-23 12-00-00).pku";
      private const string CONFLICT_TOO = "vault (conflict 2026-12-23 12-00-01).pku";
      private const string RENAMED = "renamed.pku";
      private const string RENAMED_CONFLICT = "renamed (conflict 2026-12-23 12-00-00).pku";
      private const string RECREATED = "recreated during the swap";

      // Accepted: someone recreated the vault between the two renames, and the app was
      // stopped at the very next call. A complete copy keeps the name Android gave it.
      private const string DUPLICATE = "vault (1).pku";

      private static readonly byte[] _old = TestVault.Build("old");
      private static readonly byte[] _new = TestVault.Build("new", from: _old);

      private static readonly Dictionary<string, byte[]> _otherFiles = new()
      {
         ["other.pku"] = TestVault.Build("other"),
         ["notes.txt"] = Encoding.UTF8.GetBytes("notes"),
      };

      private static readonly Dictionary<string, Func<FolderHost, Task>> _sessions = new()
      {
         ["save"] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            _ = host.Save(source, "new");
            _ = await FolderHost.WriteBackAsync(source);
            _ = host.Save(source, "new", auditRows: 3);
            _ = await FolderHost.CloseAsync(source);
         },
         ["opened only"] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            _ = host.Save(source, "old", auditRows: 3);
            _ = await FolderHost.CloseAsync(source);
         },
         ["new vault"] = static async host =>
         {
            host.RemoveElsewhere();
            IVaultSource source = await host.CreateAsync();
            _ = host.Save(source, "new");
            _ = await FolderHost.CloseAsync(source);
         },
         ["changed elsewhere"] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            host.EditElsewhere("theirs");
            _ = host.Save(source, "new");
            _ = await FolderHost.WriteBackAsync(source);
            _ = host.Save(source, "newer");
            _ = await FolderHost.CloseAsync(source);
         },
         ["removed elsewhere"] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            host.RemoveElsewhere();
            _ = host.Save(source, "new");
            _ = await FolderHost.CloseAsync(source);
         },
         ["changed just before being set aside"] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            _ = host.Save(source, "new");
            host.Folders.Once($"Rename {VAULT} >", () => host.EditElsewhere("theirs"));
            _ = await FolderHost.CloseAsync(source);
         },
         [RECREATED] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            _ = host.Save(source, "new");
            host.Folders.Once($"Rename {PART} >", () => host.EditElsewhere("theirs"));
            _ = await FolderHost.CloseAsync(source);
         },
         ["replaced after a save by a version that lacks it"] = static async host =>
         {
            byte[] before = host.Folders.Peek(VAULT)!;
            IVaultSource source = await host.OpenAsync();
            _ = host.Save(source, "new");
            _ = await FolderHost.WriteBackAsync(source);
            host.OverwriteElsewhere("theirs", from: before);
            _ = await FolderHost.CloseAsync(source);
         },
         ["rename"] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            _ = host.Save(source, "new");
            _ = await FolderHost.WriteBackAsync(source);
            _ = await FolderHost.RenameAsync(source, RENAMED);
            await FolderHost.DisposeAsync(source);
         },
         ["delete"] = static async host =>
         {
            IVaultSource source = await host.OpenAsync();
            _ = host.Save(source, "new");
            _ = await FolderHost.WriteBackAsync(source);
            _ = await host.DeleteAsync(source);
            await FolderHost.DisposeAsync(source);
         },
      };

      // The same runs serve the first five tests.
      private static readonly Dictionary<string, IReadOnlyList<Stop>> _stops = [];

      private readonly string _root = Path.Join(Path.GetTempPath(), $"passkey-copies-{Guid.NewGuid():N}");

      public static IEnumerable<object[]> Sessions => _sessions.Keys.Select(static name => new object[] { name });

      [TestInitialize]
      public void Initialize() => AppServices.Reset();

      [TestCleanup]
      public void Cleanup()
      {
         AppServices.Reset();
         if (Directory.Exists(_root))
         {
            Directory.Delete(_root, recursive: true);
         }
      }

      [TestMethod]
      /*
       * At the very instant the app is stopped, before anything repairs the folder: it may
       * be read by another device, and the app may be uninstalled.
       */
      [DynamicData(nameof(Sessions))]
      public async Task Case01_KilledAnywhere_EveryVaultInTheFolderIsComplete(string session)
      {
         foreach (Stop stop in await _exploreAsync(session))
         {
            _ = stop.Left.Folder
               .Where(static file => file.Key.EndsWith(".pku", StringComparison.Ordinal))
               .Should().OnlyContain(file => TestVault.EditsOf(file.Value) != null);
         }
      }

      [TestMethod]
      /*
       * What was saved last on this device, whether it had reached the folder or not, and on
       * the other one: all of it is in the folder after the next start.
       */
      [DynamicData(nameof(Sessions))]
      public async Task Case02_KilledAnywhere_TheNextStartHoldsWhatEachDeviceSaved(string session)
      {
         foreach (Stop stop in await _exploreAsync(session))
         {
            _ = stop.Left.Expected.Except(stop.Recovered.EditsInFolder).Should().BeEmpty(_describe(stop));
         }
      }

      [TestMethod]
      /*
       * The other files of the folder, a vault among them, are not touched.
       */
      [DynamicData(nameof(Sessions))]
      public async Task Case03_KilledAnywhere_TheOtherFilesStay(string session)
      {
         foreach (Stop stop in await _exploreAsync(session))
         {
            foreach ((string name, byte[] content) in _otherFiles)
            {
               _ = stop.Left.Folder[name].Should().Equal(content);
               _ = stop.Recovered.Folder[name].Should().Equal(content);
            }
         }
      }

      [TestMethod]
      /*
       * Nothing is left behind: no unfinished write, no older version, no private copy, and
       * a second vault only when another device had changed the first one.
       */
      [DynamicData(nameof(Sessions))]
      public async Task Case04_KilledAnywhere_TheNextStartLeavesNoStrayFile(string session)
      {
         foreach (Stop stop in await _exploreAsync(session))
         {
            string[] names = [.. stop.Recovered.Folder.Keys.Except(_otherFiles.Keys).Except([DUPLICATE])];

            _ = names.Except([VAULT, CONFLICT, RENAMED]).Should().BeEmpty(_describe(stop));
            _ = names.Length.Should().BeLessThanOrEqualTo(stop.Recovered.EditsInFolder.Contains("theirs") ? 2 : 1, _describe(stop));
            _ = stop.Recovered.Private.Should().BeEmpty(_describe(stop));
            _ = stop.Left.Folder.ContainsKey(DUPLICATE).Should().Be(stop.Recovered.Folder.ContainsKey(DUPLICATE));
            if (session != RECREATED)
            {
               _ = stop.Left.Folder.Should().NotContainKey(DUPLICATE);
            }
         }
      }

      [TestMethod]
      /*
       * Whatever a stop during the recovery leaves, the next start ends as this one would
       * have. True for each state, so for any number of stops in a row.
       */
      [DynamicData(nameof(Sessions))]
      public async Task Case05_KilledAgainDuringTheRecovery_EndsTheSame(string session)
      {
         IReadOnlyList<Stop> stops = await _exploreAsync(session);
         Dictionary<string, Stop> byState = stops.ToDictionary(static stop => stop.Left.Key);

         foreach (Stop stop in stops)
         {
            foreach (string left in stop.LeftAgain)
            {
               _ = byState[left].Recovered.Key.Should().Be(stop.Recovered.Key, _describe(stop));
            }
         }
      }

      [TestMethod]
      /*
       * The tables of Wiki/Vault-Format.md, line by line: what the record, the folder and the
       * private copy hold when the app starts, and what the folder holds then. "old" is the
       * version the session opened, "new" the one it saved, "opened" and "reopened" the same
       * two with a longer activity log. "theirs" was made from "old" on another device,
       * "after" from "new", "alien" from neither. "cut" is an unfinished file, "damaged" one
       * with a wrong byte.
       */
      // A write from "old" to "new" was in progress.
      [DataRow("old>new", "vault=old", "new", "vault=new")]
      [DataRow("old>new", "vault=old part=cut", "new", "vault=new")]
      [DataRow("old>new", "vault=old part=new", "new", "vault=new")]
      [DataRow("old>new", "previous=old part=new", "new", "vault=new")]
      [DataRow("old>new", "previous=old part=cut", "new", "vault=new")]
      [DataRow("old>new", "previous=old", "new", "vault=new")]
      [DataRow("old>new", "vault=new previous=old", "new", "vault=new")]
      [DataRow("old>new", "vault=new", "new", "vault=new")]
      [DataRow("old>new", "previous=theirs part=new", "new", "vault=theirs conflict=new")]
      [DataRow("old>new", "vault=new previous=theirs", "new", "vault=theirs conflict=new")]
      [DataRow("old>new", "vault=theirs previous=old part=new", "new", "vault=theirs conflict=new")]
      [DataRow("old>new", "vault=theirs previous=old part=cut", "new", "vault=theirs conflict=new")]
      [DataRow("old>new", "vault=theirs previous=old", "new", "vault=theirs conflict=new")]
      [DataRow("old>new", "vault=reopened previous=old", "new", "vault=reopened")]
      [DataRow("old>new", "vault=after previous=old", "new", "vault=after")]
      [DataRow("old>new", "vault=damaged previous=old", "new", "vault=damaged conflict=new")]
      [DataRow("old>new", "vault=theirs part=new", "new", "vault=theirs conflict=new")]
      [DataRow("old>new", "part=new", "new", "vault=new")]
      [DataRow("old>new", "", "new", "vault=new")]
      // The same, with nothing new but lines of the activity log.
      [DataRow("old>opened", "previous=old part=opened", "opened", "vault=opened")]
      [DataRow("old>opened", "vault=theirs previous=old", "opened", "vault=theirs")]
      [DataRow("old>opened", "vault=alien previous=old", "opened", "vault=alien conflict=opened")]
      [DataRow("old>opened", "vault=alien part=opened", "opened", "vault=alien conflict=opened")]
      [DataRow("old>opened", "vault=theirs part=opened", "opened", "vault=theirs")]
      [DataRow("old>opened", "vault=alien previous=theirs part=opened", "opened", "vault=alien conflict=opened conflict-too=theirs")]
      [DataRow("old>opened", "vault=damaged part=opened", "opened", "vault=damaged conflict=opened")]
      [DataRow("old>opened", "part=opened", "opened", "vault=opened")]
      [DataRow("old>opened", "", "opened", "vault=opened")]
      // The first write of a new vault, or of a vault put back.
      [DataRow(">new", "", "new", "vault=new")]
      [DataRow(">new", "part=cut", "new", "vault=new")]
      [DataRow(">new", "part=new", "new", "vault=new")]
      [DataRow(">new", "vault=theirs part=new", "new", "vault=theirs conflict=new")]
      [DataRow("old!new", "part=new", "new", "vault=new")]
      [DataRow("new*!reopened", "part=cut", "reopened", "vault=reopened")]
      [DataRow("new*!reopened", "", "reopened", "vault=reopened")]
      // The write of a conflict copy.
      [DataRow("old~new", "vault=theirs", "new", "vault=theirs conflict=new")]
      [DataRow("old~new", "vault=theirs part=cut", "new", "vault=theirs conflict=new")]
      [DataRow("old~new", "vault=theirs part=new", "new", "vault=theirs conflict=new")]
      [DataRow("old~new", "vault=theirs conflict=new", "new", "vault=theirs conflict=new")]
      // No write in progress, and the session had written nothing yet but its activity.
      [DataRow("old", "vault=old", "old", "vault=old")]
      [DataRow("old", "vault=old", "opened", "vault=opened")]
      [DataRow("old", "vault=old", "new", "vault=new")]
      [DataRow("old", "vault=new", "new", "vault=new")]
      [DataRow("old", "vault=reopened", "new", "vault=reopened")]
      [DataRow("old", "vault=opened", "old", "vault=opened")]
      [DataRow("old", "vault=opened", "new", "vault=new")]
      [DataRow("old", "vault=theirs", "old", "vault=theirs")]
      [DataRow("old", "vault=theirs", "opened", "vault=theirs")]
      [DataRow("old", "vault=alien", "old", "vault=alien")]
      [DataRow("old", "vault=alien", "opened", "vault=alien")]
      [DataRow("old", "vault=theirs", "new", "vault=theirs conflict=new")]
      [DataRow("old", "vault=alien", "new", "vault=alien conflict=new")]
      [DataRow("old", "vault=cut", "old", "vault=cut conflict=old")]
      [DataRow("old", "vault=cut", "new", "vault=cut conflict=new")]
      [DataRow("old", "", "old", "")]
      [DataRow("old", "", "opened", "")]
      [DataRow("old", "", "new", "vault=new")]
      [DataRow("", "", "new", "vault=new")]
      [DataRow("", "vault=theirs", "new", "vault=theirs conflict=new")]
      // No write in progress, and the session had written "new".
      [DataRow("new*", "vault=new", "new", "vault=new")]
      [DataRow("new*", "vault=new", "reopened", "vault=reopened")]
      [DataRow("new*", "vault=reopened", "new", "vault=reopened")]
      [DataRow("new*", "vault=after", "new", "vault=after")]
      [DataRow("new*", "vault=new", "newer", "vault=newer")]
      [DataRow("new*", "vault=reopened", "newer", "vault=newer")]
      [DataRow("new*", "vault=after", "newer", "vault=after conflict=newer")]
      [DataRow("new*", "vault=theirs", "newer", "vault=theirs conflict=newer")]
      [DataRow("new*", "", "newer", "vault=newer")]
      [DataRow("new*", "vault=theirs", "new", "vault=theirs conflict=new")]
      [DataRow("new*", "vault=old", "reopened", "vault=old conflict=reopened")]
      [DataRow("new*", "vault=damaged", "new", "vault=damaged conflict=new")]
      [DataRow("new*", "", "new", "")]
      public void Case06_EveryLineOfTheRecoveryTables(string record, string folder, string privateCopy, string expected)
         => _checkLine(record, folder, privateCopy, expected);

      [TestMethod]
      /*
       * The private copy is gone too: the unfinished write that is complete is all that
       * remains of the last changes. It takes the vault's name when that one is free, else
       * the name of a conflict copy. The version set aside is treated likewise.
       */
      [DataRow("old>new", "vault=old part=new", "vault=old conflict=new")]
      [DataRow("old>new", "vault=old part=cut", "vault=old")]
      [DataRow("old>new", "previous=old part=new", "vault=new")]
      [DataRow("old>new", "vault=theirs previous=old part=new", "vault=theirs conflict=new")]
      [DataRow("old>new", "vault=theirs previous=old part=cut", "vault=theirs conflict=old")]
      [DataRow("old>new", "vault=theirs previous=old", "vault=theirs conflict=old")]
      [DataRow("old>new", "vault=after previous=old", "vault=after")]
      [DataRow("old>new", "vault=theirs part=new", "vault=theirs conflict=new")]
      [DataRow("old>new", "previous=old", "vault=old")]
      [DataRow("old>opened", "vault=old part=opened", "vault=old")]
      [DataRow("old>opened", "vault=alien part=opened", "vault=alien conflict=opened")]
      [DataRow("old>opened", "vault=damaged part=opened", "vault=damaged conflict=opened")]
      [DataRow("old>opened", "part=opened", "vault=opened")]
      [DataRow("new*!reopened", "part=reopened", "vault=reopened")]
      [DataRow("old~new", "vault=theirs part=new", "vault=theirs conflict=new")]
      [DataRow("old~new", "vault=theirs part=cut", "vault=theirs")]
      public void Case07_PrivateCopyLost_TheCompletePartIsKept(string record, string folder, string expected)
         => _checkLine(record, folder, privateCopy: null, expected);

      [TestMethod]
      /*
       * The app was reinstalled, or this is another device: nothing tells what was in
       * progress. The vault is missing, and the newest unfinished write is complete.
       */
      public async Task Case08_WithoutARecord_ACompletePartReplacesAMissingVault()
      {
         using FolderHost host = new(new DeviceState(
            new Dictionary<string, byte[]>
            {
               ["vault (new 2026-12-23 09-00-00).part"] = TestVault.Build("older"),
               ["vault (new 2026-12-23 10-00-00).part"] = TestVault.Build("newest"),
               ["vault (new 2026-12-23 11-00-00).part"] = TestVault.Build("cut")[..40],
            },
            new Dictionary<string, byte[]>(),
            new HashSet<string>()));

         _ = (await host.ExistsAsync()).Should().BeTrue();
         IVaultSource source = await host.OpenAsync();

         _ = FolderHost.EditsOpen(source).Should().Be("newest");
         _ = host.EditsIn().Should().Be("newest");
         _ = host.Folders.Calls.Should().Contain($"Sync {VAULT}");
         _ = host.Folders.NamesIn().Should().HaveCount(3);
         _ = await FolderHost.CloseAsync(source);
      }

      [TestMethod]
      /*
       * Nothing tells what was in progress, and the vault is there: another device may be
       * writing, so its files are left alone. They are too when the vault is missing and
       * nothing complete can stand for it.
       */
      public async Task Case09_WithoutARecord_OtherStrayFilesAreLeftAlone()
      {
         Dictionary<string, byte[]> files = new()
         {
            [VAULT] = TestVault.Build("old"),
            [PART] = TestVault.Build("new"),
            [PREVIOUS] = TestVault.Build("older"),
         };
         using FolderHost host = new(new DeviceState(files, new Dictionary<string, byte[]>(), new HashSet<string>()));

         IVaultSource source = await host.OpenAsync();
         _ = FolderHost.EditsOpen(source).Should().Be("old");
         _ = await FolderHost.CloseAsync(source);
         _ = host.State.Folder.Should().BeEquivalentTo(files);

         host.Folders.Remove(VAULT);
         host.Folders.Put(PART, files[PART][..40]);
         Func<Task> opening = () => host.OpenAsync();
         _ = (await opening.Should().ThrowAsync<VaultFolderException>()).Which.Issue.Should().Be(VaultFolderIssue.NotFound);
         _ = (await host.ExistsAsync()).Should().BeFalse();
         _ = host.Folders.NamesIn().Should().Equal(PART, PREVIOUS);
      }

      [TestMethod]
      /*
       * Stopped right after the swap: the older version is only deleted once the new one
       * would survive a power cut.
       */
      public void Case10_RecoveredSwap_IsSyncedBeforeAnythingOlderIsDeleted()
      {
         InMemoryVaultFolders folders = _checkLine("old>new", "vault=new previous=old", "new", "vault=new");

         _ = folders.Calls.IndexOf($"Sync {VAULT}").Should().BePositive()
            .And.BeLessThan(folders.Calls.IndexOf($"Delete {PREVIOUS}"));
      }

      [TestMethod]
      /*
       * Two changes by other devices, at any two instants of a session: each version that
       * nobody replaced after having opened it is still there at the end, ours included.
       */
      public async Task Case11_ChangedTwiceDuringASave_KeepsEveryVersion()
      {
         int calls;
         using (FolderHost host = _newHost())
         {
            await _sessions["save"](host);
            calls = host.Folders.Calls.Count;
         }

         foreach (int first in Enumerable.Range(1, calls))
         {
            foreach (int second in Enumerable.Range(first, calls - first + 1))
            {
               using FolderHost host = _newHost();
               host.Folders.BeforeCall = call =>
               {
                  if (call == first)
                  {
                     host.EditElsewhere("theirs");
                  }

                  if (call == second)
                  {
                     host.EditElsewhere("theirs too");
                  }
               };

               try
               {
                  IVaultSource source = await host.OpenAsync();
                  _ = host.Save(source, "new");
                  _ = await FolderHost.CloseAsync(source);
               }
               catch (VaultFolderException)
               {
                  // Changed twice in a row: sent at the next start.
               }

               host.Restart();
               host.Folders.BeforeCall = null;
               _ = await host.Vaults.GetUnsentAsync(send: true);

               DeviceState end = host.State;
               _ = end.Expected.Except(end.EditsInFolder).Should().BeEmpty($"changed at {first} and {second}");
            }
         }
      }

      [TestMethod]
      /*
       * A power cut can also undo what the folder had not synced: the folder comes back as
       * it was at any moment since, while the record is up to date. The last changes are not
       * lost for all that.
       */
      public async Task Case12_PowerCut_LosingTheUnsyncedRenames_KeepsTheNewestEdits()
      {
         int calls;
         using (FolderHost host = _newHost())
         {
            await _sessions["save"](host);
            calls = host.Folders.Calls.Count;
         }

         int states = 0;
         foreach (int call in Enumerable.Range(1, calls))
         {
            using FolderHost host = _newHost();
            host.Folders.KillAt = (call, KillMoment.After);
            Func<Task> session = () => _sessions["save"](host);
            _ = await session.Should().ThrowAsync<ProcessKilledException>();
            DeviceState left = host.State;

            foreach (Dictionary<string, byte[]> folder in host.Folders.StatesAfterAPowerCut)
            {
               using FolderHost next = new(left with { Folder = folder });
               _ = await next.Vaults.GetUnsentAsync(send: true);

               _ = next.EditsIn().Should().Be(left.Expected.Single(), $"stopped after call {call}, folder with {string.Join(", ", folder.Keys)}");
               _ = next.PrivateCopies.Should().BeEmpty();
               states++;
            }
         }

         _ = states.Should().BeGreaterThan(calls, "some renames were not synced yet");
      }

      [TestMethod]
      /*
       * Another device writes into the version set aside while the recovery syncs the new one,
       * which can take seconds. What it wrote is nowhere else: it is not deleted.
       */
      public void Case13_VersionSetAsideChangedDuringTheRecovery_IsKept()
         => _ = _checkLine(
            "old>new",
            "vault=new previous=old",
            "new",
            "vault=new conflict=theirs",
            static folders => folders.Once($"Sync {VAULT}", () => folders.Put(PREVIOUS, _content("theirs"))));

      [TestMethod]
      /*
       * The app was stopped as it gave the vault another name, noted beforehand: the vault may
       * have it already, or not yet. Another device may have acted at the same time: it put
       * the old name back, gave the new one to a vault of its own ("alien"), or replaced ours
       * just before. A second file is only made for changes that are in none of the two.
       */
      [DataRow("vault=new", "vault=new")]
      [DataRow("renamed=new", "renamed=new")]
      [DataRow("renamed=after", "renamed=after")]
      [DataRow("renamed=theirs", "renamed=theirs renamed-conflict=new")]
      [DataRow("vault=old renamed=new", "vault=old renamed=new")]
      [DataRow("vault=theirs renamed=after", "vault=theirs renamed=after")]
      [DataRow("vault=new renamed=alien", "vault=new renamed=alien")]
      [DataRow("vault=theirs renamed=alien", "vault=theirs renamed=alien conflict=new")]
      [DataRow("", "")]
      public void Case14_StoppedDuringARename_FindsTheVaultUnderEitherName(string folder, string expected)
         => _checkLine(_recordOf("new*") with { NewName = RENAMED }, folder, "new", expected);

      [TestMethod]
      /*
       * Someone puts another vault in place of ours while the recovery syncs it. The file
       * about to be deleted is now all that is left of the vault, unless there is a private
       * copy: a last look sees that, and the recovery starts again from what is there.
       */
      [DataRow("old>new", "vault=new previous=old", "", "vault=alien conflict=old")]
      [DataRow("old>new", "vault=new previous=old", "new", "vault=alien conflict=new")]
      [DataRow("old>opened", "vault=old part=opened", "", "vault=alien conflict=opened")]
      [DataRow("old>opened", "vault=old part=opened", "opened", "vault=alien conflict=opened")]
      public void Case15_VaultReplacedDuringTheRecovery_StaysNextToOurs(string record, string folder, string privateCopy, string expected)
         => _ = _checkLine(
            record,
            folder,
            privateCopy.Length == 0 ? null : privateCopy,
            expected,
            static folders => folders.Once($"Sync {VAULT}", () => folders.Put(VAULT, _content("alien"))));

      private static FolderHost _newHost()
         => new(new DeviceState(
            new Dictionary<string, byte[]>(_otherFiles) { [VAULT] = _old },
            new Dictionary<string, byte[]>(),
            new HashSet<string> { "old" }));

      private static async Task<IReadOnlyList<Stop>> _exploreAsync(string session)
      {
         if (!_stops.TryGetValue(session, out IReadOnlyList<Stop>? stops))
         {
            using FolderHost host = _newHost();
            stops = await StopExplorer.RunAsync(
               host.State,
               _sessions[session],
               static async next => _ = await next.Vaults.GetUnsentAsync(send: true));
            _stops[session] = stops;
         }

         _ = stops.Should().NotBeEmpty();
         return stops;
      }

      // FluentAssertions formats the reason: braces of its own are none.
      private static string _describe(Stop stop)
         => $"the app was stopped with [{string.Join(", ", stop.Left.Folder.Keys)}] in the folder and [{string.Join(", ", stop.Left.PrivateEdits)}] on the device";

      /// <summary>
      /// Starts from a state written by hand, sends the private copy, and checks each file
      /// of the folder.
      /// </summary>
      /// <param name="meanwhile">What another device does as soon as the app starts again.</param>
      private InMemoryVaultFolders _checkLine(string record, string folder, string? privateCopy, string expected, Action<InMemoryVaultFolders>? meanwhile = null)
         => _checkLine(_recordOf(record), folder, privateCopy, expected, meanwhile);

      private InMemoryVaultFolders _checkLine(VaultRecord record, string folder, string? privateCopy, string expected, Action<InMemoryVaultFolders>? meanwhile = null)
      {
         InMemoryVaultFolders folders = new();
         foreach ((string name, byte[] content) in _parse(folder))
         {
            folders.Put(name, content);
         }

         WorkingCopy copy = WorkingCopy.Create(_root, record, privateCopy is null ? null : _content(privateCopy));
         meanwhile?.Invoke(folders);

         _ = new FolderWriter(folders, new ManualTimeProvider()).Send(copy, isOpen: false);

         _ = folders.NamesIn().ToDictionary(static name => name, name => folders.Peek(name)).Should().BeEquivalentTo(_parse(expected));
         _ = copy.Record!.Sending.Should().BeNull();
         _ = copy.Record.NewName.Should().BeNull();
         return folders;
      }

      /// <summary>
      /// <c>old</c>: the version last seen in the folder, with <c>*</c> when the session has
      /// put it there; <c>old>new</c>: a write in progress; <c>old!new</c>: one that puts the
      /// vault back; <c>old~new</c>: one that makes a conflict copy.
      /// </summary>
      private static VaultRecord _recordOf(string text)
      {
         string[] versions = text.Split('>', '!', '~');
         string opened = versions[0].TrimEnd('*');
         VaultFingerprint? before = opened.Length == 0 ? null : VaultFingerprint.TryRead(_content(opened));
         VaultRecord record = new(
            InMemoryVaultFolders.Folder,
            InMemoryVaultFolders.FolderName,
            VAULT,
            VAULT,
            before,
            Proof: versions[0].EndsWith('*') ? before!.LastLine : null);
         if (versions.Length == 1)
         {
            return record;
         }

         bool isReplacing = before is not null && text.Contains('>');
         VaultFingerprint after = VaultFingerprint.TryRead(_content(versions[1]))!;
         return record with
         {
            Sending = new VaultSending(
               after,
               text.Contains('~') ? CONFLICT : VAULT,
               PART,
               after.Edits != before?.Edits ? after.LastLine : record.Proof ?? before.LastLine,
               isReplacing ? PREVIOUS : null,
               isReplacing ? before!.Content : null),
         };
      }

      private static Dictionary<string, byte[]> _parse(string folder)
         => folder.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(static file => file.Split('='))
            .ToDictionary(
               static file => file[0] switch
               {
                  "vault" => VAULT,
                  "part" => PART,
                  "previous" => PREVIOUS,
                  "conflict" => CONFLICT,
                  "conflict-too" => CONFLICT_TOO,
                  "renamed" => RENAMED,
                  "renamed-conflict" => RENAMED_CONFLICT,
                  _ => throw new ArgumentException($"Unknown file: {file[0]}"),
               },
               static file => _content(file[1]));

      private static byte[] _content(string version) => version switch
      {
         "old" => _old,
         "opened" => TestVault.Build("old", auditRows: 9),
         "new" => _new,
         "reopened" => TestVault.Build("new", auditRows: 9, from: _old),
         "newer" or "after" => TestVault.Build(version, from: _new),
         "theirs" => TestVault.Build(version, from: _old),
         "alien" => TestVault.Build(version),
         "cut" => _new[..40],
         "damaged" => TestVault.Damage(_new),
         _ => throw new ArgumentException($"Unknown version: {version}"),
      };
   }
}
