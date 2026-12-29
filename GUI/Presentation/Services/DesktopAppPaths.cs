using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Folders of a Windows host: next to the program when its folder is writable
   /// (portable), otherwise in the user's local app data. The logs always go to the
   /// latter. Two hosts share their config, vaults and offline filter only when their
   /// programs sit in the same folder, or when neither folder is writable.
   /// </summary>
   internal sealed class DesktopAppPaths : IAppPaths
   {
      /// <summary>
      /// Folders of this process and user. Set <see cref="AppServices.Log"/> first, with
      /// <see cref="UserLogDirectory"/>: a program folder that is not writable is logged.
      /// </summary>
      public DesktopAppPaths()
         : this(
            Path.GetDirectoryName(Environment.ProcessPath),
            _localAppData)
      {
      }

      /// <summary>Test seam: other folders than those of this process and user.</summary>
      internal DesktopAppPaths(string? exeDirectory, string localAppData)
      {
         if (!string.IsNullOrEmpty(exeDirectory) && _isWritable(exeDirectory))
         {
            ConfigDirectory = exeDirectory;
            DefaultDatabaseDirectory = Path.GetFullPath(Path.Join(exeDirectory, "raw"));
            OfflineLeakFilterPath = Path.GetFullPath(Path.Join(exeDirectory, "pwned-ntlm.pkbf"));
            CacheDirectory = Path.GetFullPath(Path.Join(exeDirectory, "cache"));
         }
         else
         {
            ConfigDirectory = Path.Join(localAppData, "Passkey");
            DefaultDatabaseDirectory = Path.Join(ConfigDirectory, "raw");
            OfflineLeakFilterPath = Path.Join(ConfigDirectory, "pwned-ntlm.pkbf");
            CacheDirectory = Path.Join(ConfigDirectory, "cache");
            _ = Directory.CreateDirectory(ConfigDirectory);
         }

         ConfigFilePath = Path.Join(ConfigDirectory, "config.json");
         LogDirectory = _logDirectoryIn(localAppData);
      }

      /// <summary>
      /// <see cref="LogDirectory"/> of this user, for a host that opens its log before it looks
      /// for its other folders.
      /// </summary>
      public static string UserLogDirectory => _logDirectoryIn(_localAppData);

      public string ConfigDirectory { get; }
      public string ConfigFilePath { get; }
      public string DefaultDatabaseDirectory { get; }
      public string LogDirectory { get; }
      public string? OfflineLeakFilterPath { get; }
      public string CacheDirectory { get; }

      private static string _localAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

      private static string _logDirectoryIn(string localAppData) => Path.Join(localAppData, "Passkey", "logs");

      private static bool _isWritable(string directory)
      {
         try
         {
            string probe = Path.Join(directory, $".passkey-write-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
         }
         catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
         {
            AppServices.Log.Error($"Exe directory is not writable; using LocalAppData paths: {ErrorText.ForLog(ex)}");
            return false;
         }
      }
   }
}
