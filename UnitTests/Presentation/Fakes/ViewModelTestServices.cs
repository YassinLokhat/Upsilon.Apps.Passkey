using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>
   /// Wires <see cref="AppServices"/> for ViewModel tests: inline dispatcher,
   /// manual timers, recording clipboard and dialogs, real session service.
   /// </summary>
   internal static class ViewModelTestServices
   {
      public static FakeClipboardService Clipboard { get; private set; } = new();

      public static FakeDialogService Dialogs { get; private set; } = new();

      public static void Install()
      {
         AppServices.Reset();
         Clipboard = new FakeClipboardService();
         Dialogs = new FakeDialogService();
         AppServices.Ui = new InlineUiDispatcher();
         AppServices.Timers = new FakeTimerFactory();
         AppServices.Clipboard = Clipboard;
         AppServices.Dialogs = Dialogs;
         AppServices.Cryptography = UnitTestsHelper.CryptographyCenter;
         AppServices.Serialization = UnitTestsHelper.SerializationCenter;
         AppServices.PasswordFactory = UnitTestsHelper.PasswordFactory;
      }

      /// <summary>
      /// <see cref="Install"/>, plus what the login needs to open the vaults of
      /// <paramref name="defaultDatabaseDirectory"/> by username.
      /// </summary>
      public static void InstallLogin(string defaultDatabaseDirectory)
      {
         Install();
         AppServices.Paths = new FakeAppPaths(defaultDatabaseDirectory);
         AppServices.VaultSources = new PathVaultSourceFactory();
         AppServices.PasswordFactory = UnitTestsHelper.FastPasswordFactory;
      }

      /// <summary>
      /// <see cref="InstallLogin"/> on a phone: no path to pick, and the vaults in a folder of
      /// the user, <paramref name="folder"/>, unless they have not chosen one yet.
      /// </summary>
      public static FolderHost InstallFolderHost(string? folder = InMemoryVaultFolders.Folder)
      {
         InstallLogin(folder ?? string.Empty);
         AppServices.Capabilities = HostCapabilities.Mobile;
         FolderHost host = new();
         AppServices.VaultSources = host.Vaults;
         return host;
      }

      public static void Reset()
      {
         AppServices.Session.EndSession();
         AppServices.Reset();
      }
   }
}
