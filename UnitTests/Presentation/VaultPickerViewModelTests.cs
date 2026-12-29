using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The list a host without file paths shows for "Open vault": the vaults of one
   /// folder, another folder, and a vault file brought into the folder.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class VaultPickerViewModelTests
   {
      private const string FOLDER = InMemoryVaultFolders.Folder;
      private const string OTHER_FOLDER = "content://vaults/other";

      private static FakeDialogService _dialogs => ViewModelTestServices.Dialogs;

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      /*
       * Only vaults are listed, by name and conflict copies included: neither other
       * files nor the ones being written. The one picked closes the list, once.
      */
      public async Task Case01_ListsTheVaultsOfTheFolder()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.Put("b.pku", TestVault.Build("b"));
         host.Folders.Put("A.pku", TestVault.Build("a"));
         host.Folders.Put("A (conflict 2026-12-23 12-00-00).pku", TestVault.Build("a, too"));
         host.Folders.Put("notes.txt", [1]);
         host.Folders.Put("A (new 2026-12-23 12-00-00).part", TestVault.Build("unfinished"));
         VaultPickerViewModel viewModel = new(host.Vaults, FOLDER);
         List<PickedVault?> resultsAtClose = [];
         viewModel.CloseRequested += (_, _) => resultsAtClose.Add(viewModel.Result);

         await viewModel.LoadAsync();

         _ = viewModel.FolderName.Should().Be(InMemoryVaultFolders.FolderName);
         _ = _namesIn(viewModel).Should().Equal("A (conflict 2026-12-23 12-00-00).pku", "A.pku", "b.pku");
         _ = viewModel.HasMessage.Should().BeFalse();
         _ = viewModel.IsIdle.Should().BeTrue();

         viewModel.PickCommand.Execute("A.pku");
         viewModel.OnClosed();
         viewModel.PickCommand.Execute("b.pku");

         _ = resultsAtClose.Should().Equal(new PickedVault(host.Vaults.Locate(FOLDER, "A.pku"), "A.pku"));
      }

      [TestMethod]
      /*
       * Another folder replaces the list once it was tried: a refused one, or giving
       * up, leaves the list as it was. The usual folder stays the usual one, since a
       * username is still looked up there.
      */
      public async Task Case02_OtherFolder_IsCheckedFirst()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         AppSettings settings = _useSettings(FOLDER);
         host.Folders.Put(FolderHost.Vault, TestVault.Build("usual"));
         host.Folders.Put("other.pku", TestVault.Build("other"), OTHER_FOLDER);
         VaultPickerViewModel viewModel = new(host.Vaults, FOLDER);
         await viewModel.LoadAsync();
         host.Folders.ReadOnly = true;
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await viewModel.OtherFolderCommand.ExecuteAsync(null);

         string refused = Strings.Format(nameof(Strings.Msg_FolderRefused), Strings.Error_FolderUnreachable);
         _ = viewModel.Message.Should().Be(refused);
         _ = viewModel.FolderName.Should().Be(InMemoryVaultFolders.FolderName);
         _ = _namesIn(viewModel).Should().Equal(FolderHost.Vault);

         _dialogs.BrowseFolderAnswer = null;
         await viewModel.OtherFolderCommand.ExecuteAsync(null);

         _ = viewModel.Message.Should().Be(refused);

         host.Folders.ReadOnly = false;
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;
         await viewModel.OtherFolderCommand.ExecuteAsync(null);

         _ = viewModel.HasMessage.Should().BeFalse();
         _ = viewModel.FolderName.Should().Be("Other");
         _ = _namesIn(viewModel).Should().Equal("other.pku");
         _ = settings.DefaultDatabaseDirectory.Should().Be(FOLDER);

         viewModel.PickCommand.Execute("other.pku");
         _ = viewModel.Result.Should().Be(new PickedVault(host.Vaults.Locate(OTHER_FOLDER, "other.pku"), "other.pku"));
      }

      [TestMethod]
      /*
       * A vault file picked elsewhere on the device is copied into the folder, whole
       * and under its own name, and joins the list.
      */
      public async Task Case03_AddedFile_IsListed()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         byte[] vault = TestVault.Build("added");
         FakeDocument document = new(vault);
         AppServices.Files = new FakePickedFiles { Reading = () => new ExchangeFile(document, ".pku", "added.pku") };
         VaultPickerViewModel viewModel = new(host.Vaults, FOLDER);
         await viewModel.LoadAsync();
         _ = viewModel.Message.Should().Be(Strings.Msg_NoVaultInFolder);

         await viewModel.AddFileCommand.ExecuteAsync(null);

         _ = viewModel.Message.Should().Be(Strings.Msg_VaultAdded);
         _ = _namesIn(viewModel).Should().Equal("added.pku");
         _ = host.Folders.NamesIn().Should().Equal("added.pku");
         _ = host.Folders.Peek("added.pku").Should().Equal(vault);
         _ = document.IsClosed.Should().BeTrue();
      }

      [TestMethod]
      [DataRow("name taken")]
      [DataRow("not a vault")]
      [DataRow("too long")]
      [DataRow("other extension")]
      [DataRow("long name")]
      [DataRow("folder fails")]
      /*
       * A file that cannot join the folder is refused with the reason. The vault that
       * already has its name is never replaced, and nothing is left behind.
      */
      public async Task Case04_FileThatCannotBeAdded_ChangesNothing(string refusal)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         byte[] ours = TestVault.Build("ours");
         host.Folders.Put(FolderHost.Vault, ours);
         byte[] picked = refusal switch
         {
            "not a vault" => [1, 2, 3],
            "too long" => new byte[FolderWriter.MaxVaultBytes + 1],
            _ => TestVault.Build("picked"),
         };
         string name = refusal switch
         {
            "name taken" => FolderHost.Vault,
            "other extension" => "picked.txt",
            "long name" => $"{new string('x', 200)}.pku",
            _ => "picked.pku",
         };
         FakeDocument document = new(picked);
         AppServices.Files = new FakePickedFiles { Reading = () => new ExchangeFile(document, Path.GetExtension(name), name) };
         VaultPickerViewModel viewModel = new(host.Vaults, FOLDER);
         await viewModel.LoadAsync();
         host.Folders.ReadOnly = refusal == "folder fails";

         await viewModel.AddFileCommand.ExecuteAsync(null);

         _ = viewModel.Message.Should().Be(refusal switch
         {
            "name taken" => Strings.Format(nameof(Strings.Msg_VaultTargetExists), name),
            "folder fails" => Strings.Format(nameof(Strings.Msg_FolderRefused), Strings.Error_FolderUnreachable),
            "other extension" or "long name" => Strings.Msg_NotAVaultName,
            _ => Strings.Msg_NotAVault,
         });
         _ = _namesIn(viewModel).Should().Equal(FolderHost.Vault);
         _ = host.Folders.NamesIn().Should().Equal(FolderHost.Vault);
         _ = host.Folders.Peek(FolderHost.Vault).Should().Equal(ours);
         _ = document.IsClosed.Should().BeTrue();
         _ = viewModel.IsIdle.Should().BeTrue();
      }

      [TestMethod]
      [DataRow("opening")]
      [DataRow("reading")]
      [DataRow("closing")]
      [DataRow("given up")]
      /*
       * The picked file itself fails, at any moment: told as such, not as a folder
       * that fails, and nothing joins the folder. Giving up says nothing.
      */
      public async Task Case05_PickedFileThatFails_IsTold(string moment)
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         FakeDocument document = new(TestVault.Build("picked"))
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
               _ => new ExchangeFile(document, ".pku", "picked.pku"),
            },
         };
         VaultPickerViewModel viewModel = new(host.Vaults, FOLDER);
         await viewModel.LoadAsync();

         await viewModel.AddFileCommand.ExecuteAsync(null);

         _ = viewModel.Message.Should().Be(moment switch
         {
            "given up" => Strings.Msg_NoVaultInFolder,
            "opening" => Strings.Format(nameof(Strings.Msg_PickedFileFailed), Strings.Error_AccessDenied),
            _ => Strings.Format(nameof(Strings.Msg_PickedFileFailed), Strings.Error_FileAccess),
         });
         _ = host.Folders.NamesIn().Should().BeEmpty();
         _ = viewModel.IsIdle.Should().BeTrue();
      }

      [TestMethod]
      /*
       * Opened before any folder was chosen, the list asks for one, and the first
       * folder chosen becomes the usual one.
      */
      public async Task Case06_FirstFolderChosenHere_BecomesTheUsualOne()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost(folder: null);
         AppSettings settings = _useSettings(string.Empty);
         VaultPickerViewModel viewModel = new(host.Vaults, folder: null);

         await viewModel.LoadAsync();

         _ = viewModel.Message.Should().Be(Strings.Login_ChooseFolder);
         _ = viewModel.AddFileCommand.CanExecute(null).Should().BeFalse();

         _dialogs.BrowseFolderAnswer = FOLDER;
         await viewModel.OtherFolderCommand.ExecuteAsync(null);

         _ = settings.DefaultDatabaseDirectory.Should().Be(FOLDER);
         _ = viewModel.Message.Should().Be(Strings.Msg_NoVaultInFolder);
         _ = viewModel.AddFileCommand.CanExecute(null).Should().BeTrue();
      }

      [TestMethod]
      /*
       * The folder stopped answering: the reason shows, and no vault that may be gone
       * is offered.
      */
      public async Task Case07_FolderThatCannotBeListed_IsTold()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.Put(FolderHost.Vault, TestVault.Build("old"));
         VaultPickerViewModel viewModel = new(host.Vaults, FOLDER);
         await viewModel.LoadAsync();
         _ = _namesIn(viewModel).Should().Equal(FolderHost.Vault);
         host.Folders.Revoked = true;

         await viewModel.LoadAsync();

         _ = viewModel.Message.Should().Be(Strings.Format(nameof(Strings.Msg_FolderNotListed), Strings.Error_FolderAccessLost));
         _ = viewModel.Vaults.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * Somebody else can have put a file there whose name turns the text around: the list and
       * the messages show the code of that character, and the vault is still found by its name.
      */
      public async Task Case08_NameThatTurnsTheTextAround_ShowsItsCode()
      {
         const string FILE = "a\u202Ecilbup.pku";
         const string SHOWN = "a[U+202E]cilbup.pku";
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.DisplayNames[FOLDER] = "b\u202Ea";
         host.Folders.Put(FILE, TestVault.Build("ours"));
         AppServices.Files = new FakePickedFiles { Reading = static () => new ExchangeFile(new FakeDocument(TestVault.Build("picked")), ".pku", FILE) };
         VaultPickerViewModel viewModel = new(host.Vaults, FOLDER);

         await viewModel.LoadAsync();
         await viewModel.AddFileCommand.ExecuteAsync(null);

         _ = viewModel.FolderName.Should().Be("b[U+202E]a");
         _ = viewModel.Message.Should().Be(Strings.Format(nameof(Strings.Msg_VaultTargetExists), SHOWN));
         VaultChoice vault = viewModel.Vaults.Should().ContainSingle().Subject;
         _ = vault.Text.Should().Be(SHOWN);

         viewModel.PickCommand.Execute(vault.Name);

         _ = viewModel.Result.Should().Be(new PickedVault(host.Vaults.Locate(FOLDER, FILE), FILE));
      }

      private static IEnumerable<string> _namesIn(VaultPickerViewModel viewModel) => viewModel.Vaults.Select(static vault => vault.Name);

      private static AppSettings _useSettings(string folder)
      {
         AppSettings settings = new() { DefaultDatabaseDirectory = folder };
         AppServices.Settings = new InMemorySettingsStore(settings);

         return settings;
      }
   }
}
