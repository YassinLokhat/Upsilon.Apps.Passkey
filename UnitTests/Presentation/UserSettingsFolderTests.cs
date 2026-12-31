using FluentAssertions;
using System.Text;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The user settings when vaults live in a folder the user picked: creating, renaming
   /// and deleting a vault there, and exporting to, or importing from, a document of the
   /// device, which can fail at any moment.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class UserSettingsFolderTests
   {
      private const string TEST_USERNAME = nameof(UserSettingsFolderTests);
      private const string NEW_USERNAME = $"{TEST_USERNAME}_renamed";
      private const string OTHER_FOLDER = "content://vaults/other";

      private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);
      private static readonly string _fileName = FolderHost.NameOf(TEST_USERNAME);
      private static readonly string _newFileName = FolderHost.NameOf(NEW_USERNAME);

      private static FakeDialogService _dialogs => ViewModelTestServices.Dialogs;

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      /*
       * The new vault goes to the usual folder once the user agreed, named after the
       * username, and nothing of it stays on the device.
      */
      public async Task Case01_NewVault_GoesToTheDefaultFolder()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         _dialogs.ConfirmAnswer = DialogResult.Yes;

         await _createUserAsync();

         _ = _dialogs.LastError.Should().BeNull();
         _ = _dialogs.ConfirmCount.Should().Be(1);
         _ = _dialogs.Infos.Should().Equal(Strings.Format(nameof(Strings.Msg_UserCreated), TEST_USERNAME));
         _ = host.Folders.NamesIn().Should().Equal(_fileName);
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The new vault goes to another folder, which leaves the usual one as it is. The
       * first folder ever chosen becomes the usual one, and there is nothing to
       * agree on before it.
      */
      public async Task Case02_NewVault_InAnotherFolder(bool hasUsualFolder)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(hasUsualFolder ? InMemoryVaultFolders.Folder : null);
         AppSettings settings = new() { DefaultDatabaseDirectory = hasUsualFolder ? InMemoryVaultFolders.Folder : string.Empty };
         AppServices.Settings = new InMemorySettingsStore(settings);
         host.Folders.Grant(OTHER_FOLDER);
         _dialogs.ConfirmAnswer = DialogResult.No;
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await _createUserAsync();

         _ = _dialogs.LastError.Should().BeNull();
         _ = _dialogs.ConfirmCount.Should().Be(hasUsualFolder ? 1 : 0);
         _ = host.Folders.NamesIn().Should().BeEmpty();
         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().Equal(_fileName);
         _ = settings.DefaultDatabaseDirectory.Should().Be(hasUsualFolder ? InMemoryVaultFolders.Folder : OTHER_FOLDER);
      }

      [TestMethod]
      /*
       * The folder already has a vault of that name: told, and that vault is not
       * touched.
      */
      public async Task Case03_NameTaken_ChangesNothing()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         byte[] theirs = TestVault.Build("theirs");
         host.Folders.Put(_fileName, theirs);
         _dialogs.ConfirmAnswer = DialogResult.Yes;

         await _createUserAsync();

         _ = _dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_VaultTargetExists), _fileName));
         _ = host.Folders.NamesIn().Should().Equal(_fileName);
         _ = host.Folders.Peek(_fileName).Should().Equal(theirs);
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * A new username renames the vault in its folder, once its session is over.
      */
      public async Task Case04_UsernameChange_RenamesInTheFolder()
      {
         using FolderHost host = await _openAsync();

         await _changeUsernameAsync();

         _ = _dialogs.LastError.Should().BeNull();
         _ = _dialogs.Warnings.Should().BeEmpty();
         _ = _dialogs.Infos.Should().Equal(Strings.Format(nameof(Strings.Msg_CredentialsUpdated), NEW_USERNAME));
         _ = host.Folders.NamesIn().Should().Equal(_newFileName);
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      [DataRow("full")]
      [DataRow("closing")]
      [DataRow("opening")]
      /*
       * An export fails while it is written, as its document closes, or before it is
       * open: told, never as a success, and what was started is deleted, since it holds
       * passwords in clear. The session goes on.
      */
      public async Task Case05_FailedExport_DiscardsTheFile(string moment)
      {
         using FolderHost host = await _openAsync();
         int discards = 0;
         FakeDocument document = new()
         {
            Room = moment == "full" ? 10 : int.MaxValue,
            Closing = moment == "closing" ? static () => throw new IOException() : null,
         };

         await _exportAsync(() => moment == "opening"
            ? throw new InvalidOperationException()
            : new ExchangeFile(document, ".json", "export.json", () => ++discards == 1));

         _ = _dialogs.LastError.Should().Be(moment switch
         {
            "full" => _exportFailed,
            "closing" => Strings.Format(nameof(Strings.Msg_PickedFileFailed), Strings.Error_FileAccess),
            _ => Strings.Format(nameof(Strings.Msg_PickedFileFailed), Strings.Error_Unexpected),
         });
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = discards.Should().Be(moment == "opening" ? 0 : 1);
         _ = document.IsClosed.Should().Be(moment != "opening");
         _ = AppServices.Session.User.Should().NotBeNull();

         AppServices.Session.EndSession();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The device refuses to delete a failed export, or cannot: the user is told that
       * a part of it stays in clear, for them to delete.
      */
      public async Task Case06_UndiscardedExport_IsTold(bool isDiscarded)
      {
         using FolderHost host = await _openAsync();
         FakeDocument document = new() { Room = 10 };

         await _exportAsync(() => new ExchangeFile(document, ".json", "export.json", isDiscarded ? static () => true : null));

         _ = document.Written.Should().HaveCount(10);
         _ = _dialogs.LastError.Should().Be(isDiscarded ? _exportFailed : $"{_exportFailed}\n{Strings.Msg_ExportLeftInClear}");

         AppServices.Session.EndSession();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The session ends while the user picks the document of an export: they are told
       * that there is none, nothing is written, and the empty document they just created
       * goes away. One that stays holds nothing to worry about.
      */
      public async Task Case07_SessionEndedInThePicker_DiscardsTheEmptyFile(bool isDiscarded)
      {
         using FolderHost host = await _openAsync();
         int discards = 0;
         FakeDocument document = new();

         await _exportAsync(() =>
         {
            AppServices.Session.Database!.Close();
            return new ExchangeFile(document, ".json", "export.json", () =>
            {
               discards++;
               return isDiscarded;
            });
         });

         _ = discards.Should().Be(1);
         _ = document.IsClosed.Should().BeTrue();
         _ = document.Written.Should().BeEmpty();
         _ = _dialogs.LastError.Should().Be(Strings.Msg_SessionEndedBeforeExport);
         _ = _dialogs.Infos.Should().BeEmpty();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The session ends once the export is written, and its document then fails to
       * close: the failure is still told, with what stays in clear.
      */
      public async Task Case08_ExportThatOutlivesItsSession_IsStillTold(bool isDiscarded)
      {
         using FolderHost host = await _openAsync();
         FakeDocument document = new()
         {
            Closing = static () =>
            {
               AppServices.Session.Database!.Close();
               throw new IOException();
            },
         };

         await _exportAsync(() => new ExchangeFile(document, ".json", "export.json", () => isDiscarded));

         string failure = Strings.Format(nameof(Strings.Msg_PickedFileFailed), Strings.Error_FileAccess);
         _ = document.Written.Should().NotBeEmpty();
         _ = _dialogs.LastError.Should().Be(isDiscarded ? failure : $"{failure}\n{Strings.Msg_ExportLeftInClear}");
      }

      [TestMethod]
      [DataRow("access lost")]
      [DataRow("access lost during the lookup")]
      [DataRow("access lost during the creation")]
      [DataRow("refused")]
      [DataRow("given up")]
      /*
       * The folder of a new vault fails, whenever it does: told with the reason, and no
       * part of the vault stays anywhere. Giving up the choice of a folder says
       * nothing.
      */
      public async Task Case09_NewVault_FolderThatFails_LeavesNothing(string failure)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.Grant(OTHER_FOLDER);
         _dialogs.ConfirmAnswer = failure is "refused" or "given up" ? DialogResult.No : DialogResult.Yes;
         _dialogs.BrowseFolderAnswer = failure == "refused" ? OTHER_FOLDER : null;
         void loseAccess() => host.Folders.Revoked = true;
         switch (failure)
         {
            case "access lost":
               loseAccess();
               break;
            case "access lost during the lookup":
               host.Folders.Once("List", loseAccess);
               break;
            case "access lost during the creation":
               host.Folders.Once("List", () => host.Folders.Once("GetDisplayName", loseAccess));
               break;
            case "refused":
               host.Folders.ReadOnly = true;
               break;
            default:
               break;
         }

         await _createUserAsync();

         _ = _dialogs.LastError.Should().Be(failure switch
         {
            "given up" => null,
            "refused" => Strings.Format(nameof(Strings.Msg_FolderRefused), Strings.Error_FolderUnreachable),
            _ => Strings.Format(nameof(Strings.Msg_VaultCreateFailed), Environment.NewLine, Strings.Error_FolderAccessLost),
         });
         _ = host.Folders.NamesIn().Should().BeEmpty();
         _ = host.Folders.NamesIn(OTHER_FOLDER).Should().BeEmpty();
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      /*
       * Core cannot write the new vault, on a full device for instance: told, and no
       * part of it stays anywhere.
      */
      public async Task Case10_NewVault_RefusedByCore_LeavesNothing()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         AppServices.Serialization = new HookSerializationCenter { Serializing = static _ => throw new IOException("full") };

         await _createUserAsync();

         _ = _dialogs.LastError.Should().Be(
            Strings.Format(nameof(Strings.Msg_VaultCreateFailed), Environment.NewLine, Strings.Error_FileAccess));
         _ = host.Folders.NamesIn().Should().BeEmpty();
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      [DataRow("GetDisplayName")]
      [DataRow("List")]
      /*
       * A folder can take seconds to answer: the settings closed meanwhile, and nothing
       * is created behind them.
      */
      public async Task Case11_NewVault_SettingsClosedMeanwhile_CreatesNothing(string call)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         _dialogs.ConfirmAnswer = DialogResult.Yes;

         await _createUserAsync(vm => host.Folders.Once(call, vm.OnClosed));

         _ = host.Folders.Calls[^1].Should().Be(call);
         _ = host.Folders.NamesIn().Should().BeEmpty();
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = _dialogs.LastError.Should().BeNull();
      }

      [TestMethod]
      /*
       * The first folder cannot be noted in the settings: the vault is created in it
       * all the same, and the user is told that they will have to choose it again.
      */
      public async Task Case12_NewVault_FolderThatCannotBeNoted_IsTold()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         AppServices.Settings = new InMemorySettingsStore(new AppSettings()) { Saving = static () => throw new IOException() };
         _dialogs.BrowseFolderAnswer = InMemoryVaultFolders.Folder;

         await _createUserAsync();

         _ = _dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_FolderNotKept), Strings.Error_FileAccess));
         _ = host.Folders.NamesIn().Should().Equal(_fileName);
      }

      [TestMethod]
      [DataRow("replaced")]
      [DataRow("damaged")]
      [DataRow("name taken")]
      [DataRow("offline")]
      /*
       * The vault cannot be renamed once its session is over. Another program changed
       * it at the same moment: ours, with the new username, is the conflict copy.
       * Otherwise it keeps its old name. Either way the user is told which file to open.
      */
      public async Task Case13_RefusedRename_TellsWhereTheVaultIs(string cause)
      {
         using FolderHost host = await _openAsync();
         byte[] theirs = cause == "damaged" ? [1, 2, 3] : TestVault.Build("theirs");
         _dialogs.Informing = () =>
         {
            // The save is over, its write too: only the rename is left.
            _ = AppServices.Session.FlushWriteBacksAsync(_patience).GetAwaiter().GetResult();
            switch (cause)
            {
               case "replaced" or "damaged":
                  host.Folders.Put(_fileName, theirs);
                  break;
               case "name taken":
                  host.Folders.Put(_newFileName, theirs);
                  break;
               default:
                  host.Folders.Offline = true;
                  break;
            }
         };

         await _changeUsernameAsync();

         string conflict = $"{Path.GetFileNameWithoutExtension(_fileName)} (conflict 2026-12-23 12-00-00).pku";
         bool isConflict = cause is "replaced" or "damaged";
         _ = _dialogs.Warnings.Should().Equal(Strings.Format(
            isConflict ? nameof(Strings.Msg_VaultRenameConflict) : nameof(Strings.Msg_VaultRenameKept),
            Environment.NewLine,
            $"{InMemoryVaultFolders.FolderName} /\u200E {(isConflict ? conflict : _fileName)}"));
         string[] expected = cause switch
         {
            "name taken" => [_fileName, _newFileName],
            "offline" => [_fileName],
            _ => [_fileName, conflict],
         };
         _ = host.Folders.NamesIn().Should().BeEquivalentTo(expected);

         host.Folders.Offline = false;
      }

      [TestMethod]
      [DataRow("opening")]
      [DataRow("reading")]
      [DataRow("closing")]
      [DataRow("type")]
      [DataRow("given up")]
      /*
       * An import fails before its document is read: told with the reason, and the vault
       * is as it was. A document that only fails to close was read whole: the import is
       * done, and told as such.
      */
      public async Task Case14_FailedImport_IsTold(string moment)
      {
         using FolderHost host = await _openAsync();
         FakeDocument document = new(Encoding.UTF8.GetBytes("{}"))
         {
            Reading = moment == "reading" ? static () => throw new IOException() : null,
            Closing = moment == "closing" ? static () => throw new IOException() : null,
         };
         AppServices.Files = new FakePickedFiles
         {
            Reading = () => moment switch
            {
               "opening" => throw new UnauthorizedAccessException(),
               "given up" => null,
               _ => new ExchangeFile(document, moment == "type" ? ".txt" : ".json", "import"),
            },
         };
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());

         await vm.ImportAsync();

         _ = _dialogs.LastError.Should().Be(moment switch
         {
            "given up" => null,
            "opening" => Strings.Format(nameof(Strings.Msg_PickedFileFailed), Strings.Error_AccessDenied),
            "reading" => _importFailed(ImportExportError.ImportFileNotAccessible),
            "type" => _importFailed(ImportExportError.ExtensionFileNotSupported),
            _ => null,
         });
         string[] infos = moment == "closing" ? [Strings.Msg_ImportSuccess] : [];
         _ = _dialogs.Infos.Should().Equal(infos);
         _ = vm.IsBusy.Should().BeFalse();
         _ = AppServices.Session.User!.HasChanged().Should().BeFalse();

         AppServices.Session.EndSession();
      }

      [TestMethod]
      /*
       * The settings delete the vault of the session, in its folder too.
      */
      public async Task Case15_Delete_RemovesTheVaultFromTheFolder()
      {
         using FolderHost host = await _openAsync();
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());

         await vm.DeleteAsync();

         _ = _dialogs.LastError.Should().BeNull();
         _ = _dialogs.Infos.Should().Equal(Strings.Format(nameof(Strings.Msg_UserDeleted), TEST_USERNAME));
         _ = host.Folders.NamesIn().Should().BeEmpty();
         _ = host.PrivateCopies.Should().BeEmpty();
         _ = AppServices.Session.Database.Should().BeNull();
      }

      [TestMethod]
      [DataRow("changed elsewhere")]
      [DataRow("folder refuses")]
      [DataRow("session over")]
      /*
       * A deletion that did not happen is never told as done: another program changed
       * the vault, its folder refuses to delete, or the session ended just before, which
       * is not a vault changed elsewhere. The vault stays in the folder.
      */
      public async Task Case16_RefusedDeletion_TellsWhy(string cause)
      {
         using FolderHost host = await _openAsync();
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         vm.CloseRequested += (_, _) =>
         {
            switch (cause)
            {
               case "changed elsewhere":
                  host.Folders.Put(_fileName, TestVault.Build("theirs"));
                  break;
               case "folder refuses":
                  host.Folders.RefuseDelete = true;
                  break;
               default:
                  AppServices.Session.Database!.Close();
                  break;
            }
         };

         await vm.DeleteAsync();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();

         _ = _dialogs.LastError.Should().Be(cause switch
         {
            "changed elsewhere" => Strings.Login_VaultDeleteRefused,
            "folder refuses" => Strings.Msg_VaultDeleteFailed,
            _ => Strings.Msg_SessionEndedBeforeDelete,
         });
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = host.Folders.NamesIn().Should().Equal(_fileName);
         _ = host.PrivateCopies.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Other settings are saved: the user is told once the folder has them too, and the
       * session goes on.
      */
      public async Task Case17_SavedSettings_AreToldOnceInTheFolder()
      {
         using FolderHost host = await _openAsync();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
         byte[] before = host.Folders.Peek(_fileName)!;
         byte[]? whenTold = null;
         _dialogs.Informing = () => whenTold = host.Folders.Peek(_fileName);
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess()) { LogoutTimeout = 9 };
         _attachPasskeys(vm);

         await vm.SaveAsync();

         _ = _dialogs.LastError.Should().BeNull();
         _ = _dialogs.Infos.Should().Equal(Strings.Format(nameof(Strings.Msg_UserUpdated), TEST_USERNAME));
         _ = whenTold.Should().NotBeNull().And.NotEqual(before);
         _ = AppServices.Session.User!.Settings.LogoutTimeout.Should().Be(9);

         AppServices.Session.EndSession();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * A long export to a slow device outlasts the session, which ends by itself: the user
       * is told why there is no document, and what was written, in clear, is deleted. When
       * it cannot be, they are told that too.
      */
      public async Task Case18_SessionEndedDuringTheExport_IsTold(bool isDiscarded)
      {
         using FolderHost host = await _openAsync();
         int discards = 0;
         FakeDocument document = new() { Writing = static () => AppServices.Session.Database?.Close() };

         await _exportAsync(() => new ExchangeFile(document, ".json", "export.json", () =>
         {
            discards++;
            return isDiscarded;
         }));

         _ = AppServices.Session.Database.Should().BeNull();
         _ = document.Written.Should().NotBeEmpty();
         _ = _dialogs.LastError.Should().Be(isDiscarded
            ? Strings.Msg_SessionEndedBeforeExport
            : $"{Strings.Msg_SessionEndedBeforeExport}\n{Strings.Msg_ExportLeftInClear}");
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = discards.Should().Be(1);
      }

      [TestMethod]
      /*
       * The host closes the settings while the user picks the document, and the session goes
       * on: nobody waits for this export any more. Nothing is written nor told, and the
       * empty document goes away.
      */
      public async Task Case19_SettingsClosedInThePicker_ExportNothing()
      {
         using FolderHost host = await _openAsync();
         int discards = 0;
         FakeDocument document = new();
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());
         AppServices.Files = new FakePickedFiles
         {
            Writing = () =>
            {
               vm.OnClosed();
               return new ExchangeFile(document, ".json", "export.json", () => ++discards == 1);
            },
         };

         await vm.ExportAsync(json: true);

         _ = AppServices.Session.User.Should().NotBeNull();
         _ = document.Written.Should().BeEmpty();
         _ = document.IsClosed.Should().BeTrue();
         _ = discards.Should().Be(1);
         _ = _dialogs.LastError.Should().BeNull();
         _ = _dialogs.Infos.Should().BeEmpty();

         AppServices.Session.EndSession();
      }

      [TestMethod]
      /*
       * An export stops for a reason that nobody foresaw: the failure comes out, but no part
       * of the document stays, since it holds passwords in clear.
      */
      public async Task Case20_UnforeseenExportFailure_StillDiscardsTheFile()
      {
         using FolderHost host = await _openAsync();
         int discards = 0;
         FakeDocument document = new() { Writing = static () => throw new FormatException() };

         Func<Task> export = () => _exportAsync(() => new ExchangeFile(document, ".json", "export.json", () => ++discards == 1));

         _ = await export.Should().ThrowAsync<FormatException>();
         _ = document.IsClosed.Should().BeTrue();
         _ = discards.Should().Be(1);

         AppServices.Session.EndSession();
      }

      [TestMethod]
      [DataRow(true)]
      [DataRow(false)]
      /*
       * The question about the usual place is given up, for instance when the user comes back
       * too late to the app: no picker opens by itself, and nothing is created.
      */
      public async Task Case21_NewVault_QuestionGivenUp_OpensNoPicker(bool hasFolders)
      {
         using FolderHost? host = hasFolders ? ViewModelTestServices.InstallFolderHost() : null;
         if (host is null)
         {
            ViewModelTestServices.InstallLogin(Path.GetFullPath(UnitTestsHelper.ComputeDatabaseFileDirectory()));
         }

         int pickers = 0;
         _dialogs.Picking = () => pickers++;
         _dialogs.ConfirmAnswer = DialogResult.Cancel;

         await _createUserAsync();

         _ = _dialogs.ConfirmCount.Should().Be(1);
         _ = pickers.Should().Be(0);
         _ = _dialogs.LastError.Should().BeNull();
         _ = _dialogs.Infos.Should().BeEmpty();
         _ = AppServices.Session.Database.Should().BeNull();
      }

      private static string _exportFailed
         => $"{Strings.Msg_ExportFailed}\n{_describe(ImportExportError.ImportFileNotAccessible)}";

      private static string _importFailed(ImportExportError reason) => $"{Strings.Msg_ImportFailed}\n{_describe(reason)}";

      private static string _describe(ImportExportError reason)
         => EnumDisplayHelper.FormatFieldValue(nameof(ImportExportError), reason.ToString());

      private static async Task _createUserAsync(Action<UserSettingsViewModel>? opened = null)
      {
         _dialogs.KnowCredentials(TEST_USERNAME, "first passkey");
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess()) { Username = TEST_USERNAME };
         vm.Passkeys.Entries[0].Attach(new FakeSecretInput { Value = "first passkey" });
         opened?.Invoke(vm);

         await vm.SaveAsync();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
      }

      /// <summary>A session open on the user's vault, in the usual folder. A question is answered Yes.</summary>
      private static async Task<FolderHost> _openAsync()
      {
         FolderHost host = ViewModelTestServices.InstallFolderHost();
         _dialogs.ConfirmAnswer = DialogResult.Yes;
         string passkey = host.PutVaultOf(TEST_USERNAME);
         LoginViewModel login = new();
         await login.SubmitUsernameAsync(TEST_USERNAME);
         _ = (await login.SubmitPasskeyAsync(new FakeSecretInput { Value = passkey })).Should().BeTrue();
         _dialogs.KnowCredentials(NEW_USERNAME);

         return host;
      }

      private static async Task _changeUsernameAsync()
      {
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess()) { Username = NEW_USERNAME };
         _attachPasskeys(vm);

         await vm.SaveAsync();
         _ = (await AppServices.Session.FlushWriteBacksAsync(_patience)).Should().BeTrue();
      }

      /// <summary>The passkey boxes as the view fills them, unchanged.</summary>
      private static void _attachPasskeys(UserSettingsViewModel vm)
      {
         string[] passkeys = [.. AppServices.Session.User!.Passkeys];
         for (int i = 0; i < passkeys.Length; i++)
         {
            vm.Passkeys.Entries[i].Attach(new FakeSecretInput { Value = passkeys[i] });
         }
      }

      private static async Task _exportAsync(Func<ExchangeFile?> open)
      {
         AppServices.Files = new FakePickedFiles { Writing = open };
         using UserSettingsViewModel vm = new(ViewModelTestServices.GetSettingsAccess());

         await vm.ExportAsync(json: true);

         _ = vm.IsBusy.Should().BeFalse();
      }
   }
}
