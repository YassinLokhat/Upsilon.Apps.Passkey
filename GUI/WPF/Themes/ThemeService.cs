using Microsoft.Win32;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Media;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;

namespace Upsilon.Apps.Passkey.GUI.WPF.Themes
{
   /// <summary>
   /// Resolves the effective UI theme (app default, optional user override,
   /// System → OS light/dark), swaps the color resource dictionary and paints the
   /// accent chosen in App Settings over it.
   /// </summary>
   internal static class ThemeService
   {
      public const string SystemCode = ThemePreferences.SystemCode;
      public const string LightCode = ThemePreferences.LightCode;
      public const string DarkCode = ThemePreferences.DarkCode;

      /// <summary>
      /// Key prefix of the accent choices in the theme dictionaries: each theme
      /// gives every <see cref="AccentPreferences"/> code its own colour
      /// (<c>AccentChoice.Mint</c>, <c>AccentChoice.Sky</c>, …).
      /// </summary>
      public const string AccentChoicePrefix = "AccentChoice.";

      /// <summary>
      /// Theme brushes painted with the accent. Each keeps the opacity its theme
      /// gives it (full, a soft fill, a faint tint, a half-strength border) and
      /// takes the colour of the chosen accent.
      /// </summary>
      private static readonly string[] _accentBrushKeys = ["AccentBrush", "AccentSoftBrush", "ChangedBrush", "EditedBorderBrush"];

      /// <summary>The glow colour (a <see cref="Color"/>, not a brush) painted with the accent.</summary>
      private const string ACCENT_GLOW_KEY = "Glow.SoftColor";

      /// <summary>
      /// Theme preferences the client knows how to apply. Order is display order
      /// in App Settings.
      /// </summary>
      public static IReadOnlyList<AppThemeOption> Supported => ThemePreferences.Options;

      /// <summary>
      /// Last preference passed to <see cref="Apply"/> (<c>System</c>, <c>Light</c>,
      /// or <c>Dark</c>). Empty until the first apply.
      /// </summary>
      public static string CurrentPreference { get; private set; } = string.Empty;

      /// <summary>
      /// Resolved appearance actually painted (<c>Light</c> or <c>Dark</c>).
      /// Empty until the first apply, and after an apply that failed to paint.
      /// </summary>
      public static string CurrentAppearance { get; private set; } = string.Empty;

      public static bool IsDarkAppearance
         => string.Equals(CurrentAppearance, DarkCode, StringComparison.OrdinalIgnoreCase);

      /// <summary>
      /// Accent painted over the theme (an <see cref="AccentPreferences"/> code):
      /// the Strata mint until <see cref="ApplyAccent"/> chooses another.
      /// </summary>
      public static string CurrentAccent { get; private set; } = AccentPreferences.DefaultCode;

      /// <summary>
      /// Test seam for "same as system". Production reads
      /// <c>HKCU\...\Personalize\AppsUseLightTheme</c>.
      /// </summary>
      internal static Func<bool> DetectSystemLightTheme { get; set; } = _readWindowsAppsUseLightTheme;

      /// <summary>
      /// Raised on the UI thread after <see cref="Apply"/> changes the appearance
      /// (or <c>forceRefresh</c>). Prefer implementing <see cref="IThemeAware"/>
      /// on open windows / DataContexts; this event is for tests and rare listeners.
      /// </summary>
      public static event EventHandler? ThemeChanged;

      private static bool _listeningOs;

      public static AppThemeOption GetOptionOrDefault(string? code)
      {
         string resolved = GetThemeOrDefault(code);
         return Supported.First(t =>
            string.Equals(t.Code, resolved, StringComparison.OrdinalIgnoreCase));
      }

      /// <summary>
      /// Known preference or <see cref="SystemCode"/>.
      /// </summary>
      public static string GetThemeOrDefault(string? code)
      {
         if (!string.IsNullOrWhiteSpace(code))
         {
            AppThemeOption? match = Supported.FirstOrDefault(t =>
               string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
               return match.Code;
            }
         }

         return SystemCode;
      }

      /// <summary>
      /// User override when non-empty and supported; otherwise the application theme.
      /// Result is still a preference (<c>System</c>/<c>Light</c>/<c>Dark</c>), not
      /// a resolved appearance.
      /// </summary>
      public static string ResolveEffectivePreference(string? appTheme, string? userThemeOverride)
      {
         if (!string.IsNullOrWhiteSpace(userThemeOverride))
         {
            AppThemeOption? match = Supported.FirstOrDefault(t =>
               string.Equals(t.Code, userThemeOverride, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
               return match.Code;
            }
         }

         return GetThemeOrDefault(appTheme);
      }

      /// <summary>
      /// Maps a preference to <see cref="LightCode"/> or <see cref="DarkCode"/>.
      /// </summary>
      public static string ResolveAppearance(string? preference)
      {
         string code = GetThemeOrDefault(preference);
         return string.Equals(code, SystemCode, StringComparison.OrdinalIgnoreCase) ? DetectSystemLightTheme() ? LightCode : DarkCode : code;
      }

      /// <summary>
      /// Applies <see cref="ResolveEffectivePreference"/> then paints that appearance.
      /// </summary>
      public static bool ApplyEffective(
         string? appTheme,
         string? userThemeOverride,
         bool forceRefresh = false)
         => Apply(ResolveEffectivePreference(appTheme, userThemeOverride), forceRefresh);

      /// <summary>
      /// Swaps the color dictionary, syncs code-behind brushes, and updates
      /// immersive title bars. When the culture-independent appearance actually
      /// changes (or <paramref name="forceRefresh"/> is set), notifies open
      /// <see cref="IThemeAware"/> surfaces.
      /// </summary>
      /// <returns><see langword="true"/> when the painted appearance changed.</returns>
      public static bool Apply(string? preference, bool forceRefresh = false)
      {
         _ensureOsListener();

         string pref = GetThemeOrDefault(preference);
         string appearance = ResolveAppearance(pref);
         bool appearanceChanged = !string.Equals(CurrentAppearance, appearance, StringComparison.OrdinalIgnoreCase);
         bool preferenceChanged = !string.Equals(CurrentPreference, pref, StringComparison.OrdinalIgnoreCase);

         CurrentPreference = pref;
         CurrentAppearance = appearance;

         if (!appearanceChanged && !preferenceChanged && !forceRefresh)
         {
            return false;
         }

         try
         {
            _swapColorDictionary(appearance);
            FieldStateBrushes.SyncFromApplicationResources();
            SemanticBrushes.SyncFromApplicationResources();
            _notifyOpenWindows();
         }
         catch (Exception ex)
            when (ex is InvalidOperationException
            or NotSupportedException
            or ArgumentException
            or System.Runtime.InteropServices.ExternalException)
         {
            // Still recorded as painted, a failed switch would make every later
            // apply (the save, the session theme) return early above, keeping the
            // old colours until a restart: forgotten, the next apply paints again.
            // Logged here: the settings previews apply from a binding, which drops
            // the exception unseen.
            Log.Error(ex, $"Theme switch to {appearance} failed");
            CurrentAppearance = string.Empty;
            return false;
         }

         ThemeChanged?.Invoke(null, EventArgs.Empty);
         return appearanceChanged;
      }

      /// <summary>
      /// Paints <paramref name="accent"/> over the current theme (an unknown code
      /// paints the default accent). Before the first <see cref="Apply"/> it is
      /// only kept: that first paint uses it.
      /// </summary>
      /// <returns><see langword="true"/> when the accent changed.</returns>
      public static bool ApplyAccent(string? accent)
      {
         string code = AccentPreferences.GetCodeOrDefault(accent);
         if (string.Equals(CurrentAccent, code, StringComparison.Ordinal))
         {
            return false;
         }

         CurrentAccent = code;
         if (CurrentAppearance.Length > 0)
         {
            // Same path as a theme change: the dictionary is swapped with the
            // accent painted in, open windows crossfade and get notified.
            _ = Apply(CurrentPreference, forceRefresh: true);
         }

         return true;
      }

      /// <summary>Theme dictionary key holding the colour of the accent choice <paramref name="accent"/>.</summary>
      public static string AccentChoiceKey(string accent) => AccentChoicePrefix + accent;

      /// <summary>
      /// Paints <paramref name="accent"/> into a theme dictionary: every accent
      /// resource takes the colour that theme gives the choice, keeping its own
      /// opacity. A dictionary without that choice is left as it is.
      /// </summary>
      internal static void PaintAccent(ResourceDictionary colors, string accent)
      {
         ArgumentNullException.ThrowIfNull(colors);

         if (colors[AccentChoiceKey(accent)] is not SolidColorBrush { Color: Color choice })
         {
            return;
         }

         foreach (string key in _accentBrushKeys)
         {
            if (colors[key] is SolidColorBrush brush)
            {
               SolidColorBrush painted = new(Color.FromArgb(brush.Color.A, choice.R, choice.G, choice.B));
               painted.Freeze();
               colors[key] = painted;
            }
         }

         if (colors[ACCENT_GLOW_KEY] is Color glow)
         {
            colors[ACCENT_GLOW_KEY] = Color.FromArgb(glow.A, choice.R, choice.G, choice.B);
         }
      }

      /// <summary>
      /// Drops the OS theme listener. Call from application exit.
      /// </summary>
      public static void Shutdown()
      {
         if (!_listeningOs)
         {
            return;
         }

         SystemEvents.UserPreferenceChanged -= _onUserPreferenceChanged;
         _listeningOs = false;
      }

      private static void _ensureOsListener()
      {
         // SystemEvents installs a native window; without a WPF Application (unit
         // tests) that crashes the test host on unload. Live OS follow only
         // matters when there are windows to repaint.
         if (_listeningOs || Application.Current is null)
         {
            return;
         }

         SystemEvents.UserPreferenceChanged += _onUserPreferenceChanged;
         _listeningOs = true;
      }

      private static void _onUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
      {
         if (e.Category != UserPreferenceCategory.General)
         {
            return;
         }

         if (!string.Equals(CurrentPreference, SystemCode, StringComparison.OrdinalIgnoreCase))
         {
            return;
         }

         _dispatch(() => Apply(CurrentPreference, forceRefresh: true));
      }

      private static void _swapColorDictionary(string appearance)
      {
         Application? app = Application.Current;
         if (app is null)
         {
            return;
         }

         string file = string.Equals(appearance, LightCode, StringComparison.OrdinalIgnoreCase)
            ? "LightTheme.xaml"
            : "DarkTheme.xaml";
         ResourceDictionary colors = new()
         {
            Source = new Uri($"pack://application:,,,/Themes/{file}", UriKind.Absolute),
         };
         PaintAccent(colors, CurrentAccent);

         void swap()
         {
            if (app.Resources.MergedDictionaries.Count == 0)
            {
               app.Resources.MergedDictionaries.Add(colors);
               return;
            }

            app.Resources.MergedDictionaries[0] = colors;
         }

         // Open windows crossfade to the new colours rather than flashing over.
         _dispatch(() => Motion.CrossfadeTheme(swap));
      }

      private static void _notifyOpenWindows()
      {
         Application? app = Application.Current;
         if (app is null)
         {
            return;
         }

         void notify()
         {
            foreach (Window window in app.Windows.Cast<Window>().ToArray())
            {
               if (window is IThemeAware windowAware)
               {
                  windowAware.OnThemeChanged();
               }

               if (window.DataContext is IThemeAware dataContextAware)
               {
                  dataContextAware.OnThemeChanged();
               }
               else if (window.DataContext is Presentation.Models.IThemeRefreshable shared)
               {
                  shared.OnThemeChanged();
               }
            }
         }

         _dispatch(notify);
      }

      private static void _dispatch(Action action)
      {
         Application? app = Application.Current;
         if (app is null)
         {
            action();
            return;
         }

         if (app.Dispatcher.CheckAccess())
         {
            action();
         }
         else
         {
            app.Dispatcher.Invoke(action);
         }
      }

      private static bool _readWindowsAppsUseLightTheme()
      {
         try
         {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
               @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 1;
         }
         catch (Exception ex)
            when (ex is SecurityException
            or IOException
            or UnauthorizedAccessException
            or ObjectDisposedException)
         {
            return false;
         }
      }
   }
}
