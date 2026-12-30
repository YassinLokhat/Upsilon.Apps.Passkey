using Upsilon.Apps.Passkey.GUI.MAUI.Resources.Styles;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Adapters
{
   /// <summary>
   /// Paints the app with one of the two Strata colour dictionaries, the accent painted in. What
   /// refers to the colours with <c>DynamicResource</c> follows at once, on every page. While the
   /// preference is <c>System</c>, it follows the system too. UI thread only.
   /// </summary>
   internal sealed class MauiThemePlatform : IThemePlatform
   {
      private const string ACCENT_CHOICE_PREFIX = "AccentChoice.";

      private static readonly string[] _accentKeys = ["AccentBrush", "AccentSoftBrush", "ChangedBrush", "EditedBorderBrush"];

      private readonly Application _app;
      private ResourceDictionary? _colors;
      private string _preference = ThemePreferences.SystemCode;
      private string _accent = AccentPreferences.DefaultCode;

      // The appearance and the accent on screen; empty until they are painted.
      private string _painted = string.Empty;

      /// <summary>Paints nothing yet: <see cref="Apply"/> does.</summary>
      public MauiThemePlatform(Application app)
      {
         ArgumentNullException.ThrowIfNull(app);

         _app = app;
         _app.RequestedThemeChanged += _onRequestedThemeChanged;
      }

      public void Apply(string themePreference, string accent, bool forceRefresh = false)
      {
         _preference = ThemePreferences.GetCodeOrDefault(themePreference);
         _accent = AccentPreferences.GetCodeOrDefault(accent);

         // Native parts (scroll bars, menus, the keyboard's look) follow this one. The event it
         // raises finds the preference already set.
         _app.UserAppTheme = _preference switch
         {
            ThemePreferences.LightCode => AppTheme.Light,
            ThemePreferences.DarkCode => AppTheme.Dark,
            _ => AppTheme.Unspecified,
         };
         _paint(forceRefresh);
      }

      // Also raised for a change of UserAppTheme, from Apply: the second painting then does nothing.
      private void _onRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e) => _paint(forceRefresh: false);

      private void _paint(bool forceRefresh)
      {
         bool isLight = _app.RequestedTheme == AppTheme.Light;
         string wanted = $"{(isLight ? ThemePreferences.LightCode : ThemePreferences.DarkCode)} {_accent}";
         if (wanted == _painted && !forceRefresh)
         {
            return;
         }

         try
         {
            ResourceDictionary colors = isLight ? new StrataLight() : new StrataDark();
            _paintAccent(colors, _accent);

            // The new one first: the last one wins, and a removal alone tells nobody.
            ICollection<ResourceDictionary> dictionaries = _app.Resources.MergedDictionaries;
            dictionaries.Add(colors);
            if (_colors is not null)
            {
               _ = dictionaries.Remove(_colors);
            }

            _colors = colors;
            _painted = wanted;
         }
         catch (Exception ex) when (_logFailure(ex))
         {
            // Forgotten: still recorded as painted, a failure would keep the old colours for good.
            _painted = string.Empty;
         }
      }

      /// <summary>
      /// Every accent resource takes the colour that this theme gives the choice, and keeps its own
      /// opacity. A dictionary without that choice is left as it is.
      /// </summary>
      private static void _paintAccent(ResourceDictionary colors, string accent)
      {
         if (!colors.TryGetValue(ACCENT_CHOICE_PREFIX + accent, out object value) || value is not Color choice)
         {
            return;
         }

         foreach (string key in _accentKeys)
         {
            colors[key] = choice.WithAlpha(((Color)colors[key]).Alpha);
         }
      }

      private static bool _logFailure(Exception exception)
      {
         AppServices.Log.Error($"Painting the theme failed: {ErrorText.ForLog(exception)}");
         return true;
      }
   }
}
