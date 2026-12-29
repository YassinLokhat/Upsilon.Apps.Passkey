using FluentAssertions;
using System.Security;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Settings;

namespace UnitTests.Presentation
{
   /// <summary>
   /// The app settings where the usual place of the vaults is a folder the user picked, and
   /// settings that cannot be written, on every host.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class AppSettingsFolderTests
   {
      private const string FOLDER = InMemoryVaultFolders.Folder;
      private const string OTHER_FOLDER = "content://vaults/other";

      private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

      private static FakeDialogService _dialogs => ViewModelTestServices.Dialogs;

      [TestCleanup]
      public void Cleanup() => ViewModelTestServices.Reset();

      [TestMethod]
      /*
       * The address of the folder is no path, and is kept as it is when other settings are
       * saved. The page shows the name of the folder.
      */
      public async Task Case01_FolderAddress_SurvivesTheSettingsPage()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         InMemorySettingsStore store = _useSettings(new AppSettings { DefaultDatabaseDirectory = FOLDER });
         using AppSettingsViewModel viewModel = new();
         _ = SpinWait.SpinUntil(() => viewModel.DefaultFolderLabel == InMemoryVaultFolders.FolderName, _patience).Should().BeTrue();
         int saved = 0;
         int closed = 0;
         store.Saving = () => saved++;
         viewModel.CloseRequested += (_, _) => closed++;
         viewModel.LoginIdleTimeoutSeconds = 12;

         await viewModel.SaveCommand.ExecuteAsync(null);

         _ = store.Current.DefaultDatabaseDirectory.Should().Be(FOLDER);
         _ = store.Current.LoginIdleTimeoutSeconds.Should().Be(12);
         _ = saved.Should().Be(1);
         _ = closed.Should().Be(1);
      }

      [TestMethod]
      /*
       * Back to the settings of a new installation: the user has to choose the folder
       * again, and nothing in it is touched.
      */
      public async Task Case02_Reset_ForgetsTheFolderOnly()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         host.Folders.Put(FolderHost.Vault, TestVault.Build("old"));
         InMemorySettingsStore store = _useSettings(new AppSettings { DefaultDatabaseDirectory = FOLDER, LoginIdleTimeoutSeconds = 99 });
         using AppSettingsViewModel viewModel = new();
         _ = SpinWait.SpinUntil(() => viewModel.DefaultFolderLabel.Length != 0, _patience).Should().BeTrue();

         await viewModel.ResetCommand.ExecuteAsync(null);

         _ = store.Current.DefaultDatabaseDirectory.Should().BeEmpty();
         _ = store.Current.LoginIdleTimeoutSeconds.Should().Be(new AppSettings().LoginIdleTimeoutSeconds);
         _ = viewModel.DefaultFolderLabel.Should().BeEmpty();
         _ = host.EditsIn().Should().Be("old");
         _ = host.Folders.Calls.Should().OnlyContain(static call => call == "GetDisplayName");
      }

      [TestMethod]
      /*
       * Another usual folder is tried as soon as it is picked, and a refused one is told.
       * It counts once the settings are saved.
      */
      public async Task Case03_AnotherFolder_IsTriedFirst()
      {
         using FolderHost host = ViewModelTestServices.InstallFolderHost();
         InMemorySettingsStore store = _useSettings(new AppSettings { DefaultDatabaseDirectory = FOLDER });
         using AppSettingsViewModel viewModel = new();
         host.Folders.Grant(OTHER_FOLDER);
         host.Folders.ReadOnly = true;
         _dialogs.BrowseFolderAnswer = OTHER_FOLDER;

         await viewModel.BrowseCommand.ExecuteAsync(null);

         _ = _dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_FolderRefused), Strings.Error_FolderUnreachable));
         _ = viewModel.DefaultDatabaseDirectory.Should().Be(FOLDER);

         host.Folders.ReadOnly = false;
         await viewModel.BrowseCommand.ExecuteAsync(null);

         _ = viewModel.DefaultDatabaseDirectory.Should().Be(OTHER_FOLDER);
         _ = SpinWait.SpinUntil(() => viewModel.DefaultFolderLabel == "Other", _patience).Should().BeTrue();
         _ = store.Current.DefaultDatabaseDirectory.Should().Be(FOLDER);

         await viewModel.SaveCommand.ExecuteAsync(null);
         _ = store.Current.DefaultDatabaseDirectory.Should().Be(OTHER_FOLDER);
      }

      [TestMethod]
      [DataRow(typeof(IOException), false)]
      [DataRow(typeof(UnauthorizedAccessException), false)]
      [DataRow(typeof(SecurityException), false)]
      [DataRow(typeof(IOException), true)]
      /*
       * Settings that cannot be written, on the PC too: told with the reason, and the page
       * stays open to try again. They are used meanwhile.
      */
      public async Task Case04_SettingsThatCannotBeWritten_AreTold(Type failure, bool isReset)
      {
         ViewModelTestServices.Install();
         InMemorySettingsStore store = _useSettings(new AppSettings { LoginIdleTimeoutSeconds = 99 });
         store.Saving = () => throw (Exception)Activator.CreateInstance(failure)!;
         using AppSettingsViewModel viewModel = new() { LoginIdleTimeoutSeconds = 12 };
         int closed = 0;
         viewModel.CloseRequested += (_, _) => closed++;
         AsyncRelayCommand command = isReset ? viewModel.ResetCommand : viewModel.SaveCommand;

         await command.ExecuteAsync(null);

         string reason = failure == typeof(IOException)
            ? Strings.Error_FileAccess
            : failure == typeof(UnauthorizedAccessException) ? Strings.Error_AccessDenied : Strings.Error_Unexpected;
         _ = _dialogs.LastError.Should().Be(Strings.Format(nameof(Strings.Msg_AppSettingsSaveFailed), reason));
         _ = closed.Should().Be(0);
         _ = store.Current.LoginIdleTimeoutSeconds.Should().Be(isReset ? new AppSettings().LoginIdleTimeoutSeconds : 12);

         store.Saving = null;
         await command.ExecuteAsync(null);
         _ = closed.Should().Be(1);
      }

      [TestMethod]
      /*
       * On the PC, the usual place of the vaults is a path. Somebody else can have named one of
       * its folders: only the text shown has the code of what turns it around.
      */
      public async Task Case05_PathHost_ShowsThePath()
      {
         ViewModelTestServices.Install();
         _ = _useSettings(new AppSettings());
         using AppSettingsViewModel viewModel = new();
         string directory = Path.GetFullPath(".");
         _dialogs.BrowseFolderAnswer = directory;

         await viewModel.BrowseCommand.ExecuteAsync(null);

         _ = viewModel.DefaultDatabaseDirectory.Should().Be(directory);
         _ = viewModel.DefaultFolderLabel.Should().Be(directory);

         // Windows can give the temporary folder by its short name: the full path has the long one.
         string parent = Path.GetFullPath(Directory.CreateTempSubdirectory("pku-").FullName);
         try
         {
            directory = Directory.CreateDirectory(Path.Join(parent, "a\u202Ereihc")).FullName;
            _dialogs.BrowseFolderAnswer = directory;

            await viewModel.BrowseCommand.ExecuteAsync(null);

            _ = viewModel.DefaultDatabaseDirectory.Should().Be(directory);
            _ = viewModel.DefaultFolderLabel.Should().Be(Path.Join(parent, "a[U+202E]reihc"));
         }
         finally
         {
            Directory.Delete(parent, recursive: true);
         }
      }

      private static InMemorySettingsStore _useSettings(AppSettings settings)
      {
         InMemorySettingsStore store = new(settings);
         AppServices.Settings = store;

         return store;
      }
   }
}
