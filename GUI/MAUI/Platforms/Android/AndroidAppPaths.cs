using Android.Content;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Folders of the app's private storage, which no other app can read. The vaults are not there:
   /// the user picks their folder, so there is none by default.
   /// </summary>
   internal sealed class AndroidAppPaths : IAppPaths
   {
      /// <summary>Folders of this app.</summary>
      public AndroidAppPaths()
      {
         ConfigDirectory = _pathOf(_context.FilesDir);
         ConfigFilePath = Path.Join(ConfigDirectory, "config.json");
         LogDirectory = UserLogDirectory;
         CacheDirectory = _pathOf(_context.CacheDir);
      }

      /// <summary>
      /// <see cref="LogDirectory"/>, for a host that opens its log before it looks for its other
      /// folders. In the storage that Android never backs up, whatever the manifest says.
      /// </summary>
      public static string UserLogDirectory => Path.Join(_pathOf(_context.NoBackupFilesDir), "logs");

      public string ConfigDirectory { get; }
      public string ConfigFilePath { get; }
      public string DefaultDatabaseDirectory => string.Empty;
      public string LogDirectory { get; }
      public string? OfflineLeakFilterPath => null;
      public string CacheDirectory { get; }

      private static Context _context => Android.App.Application.Context;

      private static string _pathOf(Java.IO.File? directory)
         => directory?.AbsolutePath ?? throw new InvalidOperationException("Android gave no private folder.");
   }
}
