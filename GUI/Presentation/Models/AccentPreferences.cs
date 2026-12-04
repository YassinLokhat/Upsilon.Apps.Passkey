using Upsilon.Apps.Passkey.GUI.Presentation.Localization;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>
   /// Persisted accent colour codes (user settings, activity <c>FieldValue</c>).
   /// Hosts map each code to the colour it paints in their light and dark themes.
   /// </summary>
   internal static class AccentPreferences
   {
      public const string MintCode = "Mint";
      public const string SkyCode = "Sky";
      public const string BlueCode = "Blue";
      public const string VioletCode = "Violet";
      public const string PinkCode = "Pink";
      public const string LimeCode = "Lime";

      /// <summary>The Strata accent, painted until another one is chosen.</summary>
      public const string DefaultCode = MintCode;

      private static readonly string[] _codes = [MintCode, SkyCode, BlueCode, VioletCode, PinkCode, LimeCode];

      /// <summary>
      /// Accent choices in settings display order: around the colour wheel,
      /// starting from the default.
      /// </summary>
      public static IReadOnlyList<AppAccentOption> Options =>
      [
         new(MintCode, Strings.EnumValue_Accent_Mint),
         new(SkyCode, Strings.EnumValue_Accent_Sky),
         new(BlueCode, Strings.EnumValue_Accent_Blue),
         new(VioletCode, Strings.EnumValue_Accent_Violet),
         new(PinkCode, Strings.EnumValue_Accent_Pink),
         new(LimeCode, Strings.EnumValue_Accent_Lime),
      ];

      /// <summary>
      /// The known code matching <paramref name="code"/> (any case), else
      /// <see cref="DefaultCode"/>: no vault open, or a vault without an accent
      /// of its own, shows the default.
      /// </summary>
      public static string GetCodeOrDefault(string? code)
         => _known(code) ?? DefaultCode;

      /// <summary>Whether <paramref name="code"/> names an accent (any case); empty or unknown, it does not.</summary>
      public static bool IsKnown(string? code)
         => _known(code) is not null;

      public static AppAccentOption GetOptionOrDefault(string? code)
      {
         string known = GetCodeOrDefault(code);
         return Options.First(o => string.Equals(o.Code, known, StringComparison.Ordinal));
      }

      private static string? _known(string? code)
         => _codes.FirstOrDefault(x => string.Equals(x, code?.Trim(), StringComparison.OrdinalIgnoreCase));
   }
}
