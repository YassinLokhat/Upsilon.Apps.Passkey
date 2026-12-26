using Upsilon.Apps.Passkey.Utils.LeakFilter;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>
   /// Machine-wide application preferences persisted as JSON by
   /// <see cref="Ports.IAppSettingsStore"/>. Host-dependent paths are filled by
   /// the store from <see cref="Ports.IAppPaths"/>.
   /// </summary>
   internal sealed class AppSettings
   {
      public string DefaultDatabaseDirectory { get; set; } = string.Empty;

      // No language, theme or accent here: with no vault open the client follows
      // Windows, and each vault picks its own in its user settings. A 2.0.0
      // config.json that still carries a language or theme loads unchanged
      // (unknown properties are skipped).

      public const int DEFAULT_LOGIN_IDLE_TIMEOUT_SECONDS = 5;

      /// <summary>
      /// Seconds of inactivity on the login screen before credentials and any
      /// half-open session are cleared. <c>0</c> disables the idle reset (not
      /// recommended; raises <c>IdleLoginDisabled</c>).
      /// </summary>
      public int LoginIdleTimeoutSeconds { get; set; } = DEFAULT_LOGIN_IDLE_TIMEOUT_SECONDS;

      public const int DEFAULT_BACKGROUND_LOCK_SECONDS = 30;

      /// <summary>
      /// Most seconds an open vault may stay in the background. A longer delay in a
      /// <c>config.json</c> counts as this one.
      /// </summary>
      public const int MAX_BACKGROUND_LOCK_SECONDS = 300;

      /// <summary>
      /// Seconds the app may stay in the background before an open vault is closed on
      /// resume, at most <see cref="MAX_BACKGROUND_LOCK_SECONDS"/>. <c>0</c> closes it on
      /// every return. Only hosts with
      /// <see cref="Ports.IAppLifecycle"/> (mobile) use it.
      /// </summary>
      public int BackgroundLockSeconds { get; set; } = DEFAULT_BACKGROUND_LOCK_SECONDS;

      /// <summary>
      /// When <see langword="true"/> and the <c>.pkbf</c> exists, use it after HIBP/XON fail.
      /// Disabling never deletes the on-disk filter.
      /// </summary>
      public bool LocalLeakDatabaseEnabled
      {
         get => LeakFilterConfig.Enabled;
         set => LeakFilterConfig.Enabled = value;
      }

      /// <summary>
      /// Days between background refreshes of an existing <c>.pkbf</c> at startup.
      /// <c>0</c> disables auto-update. Never triggers a first full build (too heavy
      /// for automatic use).
      /// </summary>
      public int LocalLeakDatabaseAutoUpdateFrequency
      {
         get => LeakFilterConfig.AutoUpdateFrequency;
         set => LeakFilterConfig.AutoUpdateFrequency = value;
      }

      /// <summary>
      /// Bloom quality preset (<c>Balanced</c>, <c>Strict</c>, <c>Paranoid</c>).
      /// Applied on the next full build / rebuild; incremental updates keep the
      /// on-disk filter sizing.
      /// </summary>
      public string LocalLeakDatabaseQuality
      {
         get => LeakFilterQuality.CodeFromRate(LeakFilterConfig.FalsePositiveRate);
         set => LeakFilterConfig.FalsePositiveRate = LeakFilterQuality.RateFromCode(value);
      }

      internal readonly LeakFilterConfig LeakFilterConfig = new(string.Empty);
   }
}
