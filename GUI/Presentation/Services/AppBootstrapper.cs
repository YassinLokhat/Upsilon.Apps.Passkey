using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>The start every host shares, once its ports are set and before its first view.</summary>
   internal static class AppBootstrapper
   {
      private static bool _hasConfigLoadError;

      /// <summary>
      /// Loads the app settings and the offline leak filter they ask for, applies the
      /// system's language and theme, then updates the filter in the background when it
      /// is due. Call it once, on the UI thread.
      /// </summary>
      /// <exception cref="InvalidOperationException">
      /// The host set neither <see cref="AppServices.Settings"/> nor <see cref="AppServices.Paths"/>.
      /// </exception>
      public static void Start()
      {
         IAppSettingsStore settings = AppServices.Settings ??= new JsonAppSettingsStore(
            AppServices.Paths ?? throw new InvalidOperationException("No application paths registered."));

         // No config file yet (first launch) is expected, not an error worth a warning.
         bool isFirstLaunch = !File.Exists(settings.ConfigFilePath);
         _hasConfigLoadError = !settings.Load() && !isFirstLaunch;

         if (AppServices.PasswordFactory is PasswordFactory factory)
         {
            factory.ReloadLocalFilter(settings.Current.LeakFilterConfig);
         }

         // No vault is open yet: the system's language (English when it is not shipped)
         // and theme, with the default accent. A vault's own replace them on login.
         _ = LocalizationService.Apply(LocalizationService.SystemCode);
         AppServices.Theme?.Apply(ThemePreferences.SystemCode, AccentPreferences.DefaultCode);

         // Refreshes an existing .pkbf only, never a first full build (too heavy).
         AppServices.OfflineLeakFilterUpdate.TryStartAutoUpdate();
      }

      /// <summary>
      /// Whether <see cref="Start"/> found a config file it could not load, and used the
      /// defaults instead. True once: the host shows its warning over its first view.
      /// </summary>
      public static bool TryConsumeConfigLoadError()
      {
         bool hasError = _hasConfigLoadError;
         _hasConfigLoadError = false;
         return hasError;
      }
   }
}
