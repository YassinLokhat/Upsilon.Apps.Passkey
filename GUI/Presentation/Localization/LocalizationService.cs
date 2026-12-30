using System.Globalization;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Localization
{
   /// <summary>
   /// Applies the UI culture and lists languages shipping with the clients.
   /// To add a language: copy <c>Strings.resx</c> → <c>Strings.xx.resx</c>, translate,
   /// then append one entry to <see cref="Shipped"/>.
   /// Translators must keep both <c>EnumValue_ActivityEventType_*</c> (short labels)
   /// and <c>Activity_*</c> (full Message sentences) in sync — see Wiki WPF Client Localization.
   /// </summary>
   internal static class LocalizationService
   {
      public const string SystemCode = "System";
      public const string DefaultLanguageCode = "en";

      /// <summary>
      /// Cultures with a satellite resource assembly. Order is display order in
      /// User settings after <see cref="SystemCode"/>.
      /// </summary>
      public static IReadOnlyList<AppLanguage> Shipped { get; } =
      [
         new(DefaultLanguageCode, "English"),
         new("fr", "Français"),
      ];

      /// <summary>
      /// Language preferences the client knows how to apply. Order is display
      /// order in User settings. <see cref="SystemCode"/> follows the OS UI
      /// language when we ship it; otherwise English.
      /// </summary>
      public static IReadOnlyList<AppLanguage> Supported =>
      [
         new(SystemCode, Strings.EnumValue_Theme_System),
         .. Shipped,
      ];

      private static readonly string _osUiLanguageAtLoad =
         CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

      /// <summary>
      /// Test seam for "same as system". Production captures
      /// <see cref="CultureInfo.CurrentUICulture"/> at process load, before
      /// <see cref="Apply"/> overwrites it.
      /// </summary>
      internal static Func<string> DetectSystemLanguageCode { get; set; } = static () => _osUiLanguageAtLoad;

      // Volatile: texts are built on worker threads too.
      private static volatile CultureInfo? _applied;

      /// <summary>
      /// The culture of every text, number and sort of the app: the last one <see cref="Apply"/>
      /// set, whatever the thread says. .NET gives a thread its former culture back when the
      /// asynchronous method that changed it returns to its caller.
      /// </summary>
      public static CultureInfo Culture => _applied ?? CultureInfo.CurrentUICulture;

      /// <summary>Compares and sorts what the user reads, in <see cref="Culture"/>.</summary>
      public static StringComparer TextComparer => StringComparer.Create(Culture, ignoreCase: false);

      /// <summary>
      /// Raised after <see cref="Apply"/> changes the culture and refreshed
      /// <see cref="LocalizationCatalog"/>. Must be applied from the UI thread;
      /// hosts subscribe once to refresh their open windows / pages, and
      /// ViewModels with computed strings (titles, combo items) re-read them.
      /// </summary>
      public static event EventHandler? LanguageChanged;

      public static AppLanguage GetLanguageOrDefault(string? code)
      {
         if (!string.IsNullOrWhiteSpace(code))
         {
            AppLanguage? match = Supported.FirstOrDefault(l =>
               string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
               return match;
            }
         }

         return Supported[0];
      }

      /// <summary>
      /// Maps a preference to a shipped culture code.
      /// </summary>
      public static string ResolveCultureCode(string? preference)
      {
         string code = GetLanguageOrDefault(preference).Code;
         if (!string.Equals(code, SystemCode, StringComparison.OrdinalIgnoreCase))
         {
            return code;
         }

         string os = DetectSystemLanguageCode();
         AppLanguage? match = Shipped.FirstOrDefault(l =>
            string.Equals(l.Code, os, StringComparison.OrdinalIgnoreCase));
         return match?.Code ?? DefaultLanguageCode;
      }

      /// <summary>
      /// Picks the OS UI language when we ship it; otherwise English.
      /// </summary>
      public static string ResolveDefaultLanguageCode()
         => ResolveCultureCode(SystemCode);

      /// <summary>
      /// Sets <see cref="Culture"/>: that of <paramref name="languageCode"/> when it
      /// is a known preference, else of <see cref="SystemCode"/> (an empty vault
      /// language follows Windows, like the login screen). When the culture
      /// actually changes (or <paramref name="forceRefresh"/> is set), refreshes
      /// <see cref="LocalizationCatalog"/> bindings and raises <see cref="LanguageChanged"/>.
      /// The frameworks get it here too: a host never sets the culture of a thread.
      /// </summary>
      /// <returns><see langword="true"/> when the culture code changed.</returns>
      public static bool Apply(string? languageCode, bool forceRefresh = false)
      {
         string cultureCode = ResolveCultureCode(languageCode);
         string previous = Culture.TwoLetterISOLanguageName;
         bool changed = !string.Equals(previous, cultureCode, StringComparison.OrdinalIgnoreCase);

         CultureInfo culture = CultureInfo.GetCultureInfo(cultureCode);

         _applied = culture;

         // For what the frameworks format themselves. The defaults reach every thread that was
         // never given a culture of its own; only a thread that was (WPF's) is given one here.
         CultureInfo.DefaultThreadCurrentCulture = culture;
         CultureInfo.DefaultThreadCurrentUICulture = culture;
         if (!Equals(CultureInfo.CurrentCulture, culture))
         {
            CultureInfo.CurrentCulture = culture;
         }

         if (!Equals(CultureInfo.CurrentUICulture, culture))
         {
            CultureInfo.CurrentUICulture = culture;
         }

         if (!changed && !forceRefresh)
         {
            return false;
         }

         LocalizationCatalog.Instance.NotifyLanguageChanged();
         LanguageChanged?.Invoke(null, EventArgs.Empty);
         return changed;
      }
   }
}
