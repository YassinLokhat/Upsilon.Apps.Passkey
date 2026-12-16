using Upsilon.Apps.Passkey.GUI.Presentation.Localization;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>
   /// Persisted theme preference codes (user settings, activity <c>FieldValue</c>).
   /// Hosts map them to their own resources.
   /// </summary>
   internal static class ThemePreferences
   {
      public const string SystemCode = "System";
      public const string LightCode = "Light";
      public const string DarkCode = "Dark";

      /// <summary>Theme choices in settings display order.</summary>
      public static IReadOnlyList<AppThemeOption> Options =>
      [
         new(SystemCode, Strings.EnumValue_Theme_System),
         new(LightCode, Strings.EnumValue_Theme_Light),
         new(DarkCode, Strings.EnumValue_Theme_Dark),
      ];

      public static AppThemeOption GetOptionOrDefault(string? code)
      {
         string known = GetCodeOrDefault(code);
         return Options.First(o => string.Equals(o.Code, known, StringComparison.Ordinal));
      }

      /// <summary>
      /// The known code matching <paramref name="code"/> (any case), else
      /// <see cref="SystemCode"/>: no vault open, or a vault without a theme of
      /// its own, follows Windows.
      /// </summary>
      public static string GetCodeOrDefault(string? code)
         => _known(code) ?? SystemCode;

      // The codes are those of Options: one list to keep in step.
      private static string? _known(string? code)
         => Options.Select(o => o.Code).FirstOrDefault(x => string.Equals(x, code?.Trim(), StringComparison.OrdinalIgnoreCase));
   }
}
