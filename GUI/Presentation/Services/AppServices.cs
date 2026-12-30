using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Composition root locator shared by hosts. Hosts assign platform ports at
   /// startup, then call <see cref="AppBootstrapper.Start"/>; tests replace
   /// properties then call <see cref="Reset"/>.
   /// </summary>
   internal static class AppServices
   {
      public static IDialogService? Dialogs { get; set; }

      public static IAppInfo Info { get; set; } = new AssemblyAppInfo(typeof(AppServices).Assembly);

      public static IAppLog Log { get; set; } = new NullAppLog();

      /// <summary>
      /// Set by hosts whose process an error would end: the error of a command is then logged, told
      /// to the user through <see cref="Dialogs"/>, and the app goes on. <c>null</c> elsewhere: the
      /// error leaves the command, for the host's own handler.
      /// </summary>
      public static UnexpectedErrors? Errors { get; set; }

      public static INavigationService Navigation { get; set; } = new NavigationService();

      public static IUiDispatcher? Ui { get; set; }

      public static IUiTimerFactory? Timers { get; set; }

      public static IAppPaths? Paths { get; set; }

      public static IAppSettingsStore? Settings { get; set; }

      /// <summary>
      /// Folder where username-named vaults are looked up and created: the configured
      /// <see cref="Models.AppSettings.DefaultDatabaseDirectory"/>, else the host default.
      /// A path, or the address of a folder the user granted (<see cref="FolderVaults"/>).
      /// <c>null</c> when the host registered no <see cref="Paths"/>, or has no default
      /// folder and the user chose none yet.
      /// </summary>
      public static string? DefaultVaultDirectory
      {
         get
         {
            if (Paths is not { } paths)
            {
               return null;
            }

            string? configured = Settings?.Current.DefaultDatabaseDirectory;
            string directory = string.IsNullOrWhiteSpace(configured) ? paths.DefaultDatabaseDirectory : configured;
            return string.IsNullOrWhiteSpace(directory) ? null : directory;
         }
      }

      public static IHostCapabilities Capabilities { get; set; } = HostCapabilities.Desktop;

      public static IThemePlatform? Theme { get; set; }

      public static ILauncher? Launcher { get; set; }

      /// <summary>Set by hosts whose app the system can hide or kill (mobile), before <see cref="AppBootstrapper.Start"/>.</summary>
      public static IAppLifecycle? Lifecycle { get; set; }

      /// <summary>
      /// What to do when the app leaves the screen and comes back; <c>null</c> without a
      /// <see cref="Lifecycle"/>. Created by <see cref="AppBootstrapper.Start"/>.
      /// </summary>
      public static AppBackground? Background { get; set; }

      /// <summary>
      /// The app's clocks. A host whose steady clock stops while the device sleeps replaces
      /// it, first of all: the services read it when they are created.
      /// </summary>
      public static TimeProvider Time { get; set; } = TimeProvider.System;

      public static IVaultSourceFactory? VaultSources { get; set; }

      /// <summary><c>null</c> on hosts that open vaults by path.</summary>
      public static FolderVaults? FolderVaults => VaultSources as FolderVaults;

      public static IClipboardService? Clipboard { get; set; }

      /// <summary>Defaults to the dialog path pickers when unset.</summary>
      public static IFileExchange? Files { get; set; }

      /// <summary>Single runner for manual and automatic <c>.pkbf</c> builds; idle on hosts without the offline filter.</summary>
      public static OfflineLeakFilterUpdateService OfflineLeakFilterUpdate { get; set; } = new();

      public static ISessionService Session { get; set; } = new SessionService();

      public static ICryptographyCenter Cryptography { get; set; } = new CryptographyCenter();

      public static ISerializationCenter Serialization { get; set; } = new JsonSerializationCenter();

      public static IPasswordFactory PasswordFactory { get; set; } = new PasswordFactory();

      public static ISecretMemoryProtector SecretProtector { get; set; } = new SecretMemoryProtector();

      /// <summary>Restores library defaults and clears host ports. Test cleanup only.</summary>
      public static void Reset()
      {
         Dialogs = null;
         Info = new AssemblyAppInfo(typeof(AppServices).Assembly);
         Log = new NullAppLog();
         Errors = null;
         Navigation = new NavigationService();
         Ui = null;
         Timers = null;
         Paths = null;
         Settings = null;
         Capabilities = HostCapabilities.Desktop;
         Theme = null;
         Launcher = null;
         Lifecycle = null;
         Background?.Dispose();
         Background = null;
         Time = TimeProvider.System;
         VaultSources = null;
         Clipboard = null;
         Files = null;
         OfflineLeakFilterUpdate = new OfflineLeakFilterUpdateService();
         Session = new SessionService();
         Cryptography = new CryptographyCenter();
         Serialization = new JsonSerializationCenter();
         PasswordFactory = new PasswordFactory();
         SecretProtector = new SecretMemoryProtector();
      }
   }
}
