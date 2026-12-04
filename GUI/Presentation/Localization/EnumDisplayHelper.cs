using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Localization
{
   /// <summary>
   /// Localizes enum values stored in activity <c>FieldValue</c> (Core persists
   /// <see cref="Enum.ToString()"/> names, not translated text).
   /// </summary>
   internal static class EnumDisplayHelper
   {
      private const string ACCOUNT_OPTION_PREFIX = "EnumValue_AccountOption_";
      private const string ALERT_KIND_PREFIX = "EnumValue_AlertKind_";
      private const string IMPORT_EXPORT_ERROR_PREFIX = "EnumValue_ImportExportError_";

      public static string FormatFieldValue(string? fieldName, string? fieldValue)
      {
         return string.IsNullOrWhiteSpace(fieldValue)
            ? fieldValue ?? string.Empty
            : fieldName switch
            {
               nameof(AccountOption) or "Options" => _formatAccountOption(fieldValue),
               "AlertsToNotify" => _formatAlertsToNotify(fieldValue),
               "Theme" => _formatTheme(fieldValue),
               "Accent" => _formatAccent(fieldValue),
               "Language" => _formatLanguage(fieldValue),
               nameof(ImportExportError) or "errorLog" => _formatImportExportError(fieldValue),
               _ => fieldValue,
            };
      }

      private static string _formatAccountOption(string stored)
      {
         return stored is "None" or "0" ? Strings.EnumValue_None : _formatFlags(stored, _accountOptionLabel);
      }

      private static string _formatAlertsToNotify(string stored)
      {
         if (stored is "None" or "[]" or "0")
         {
            return Strings.EnumValue_None;
         }

         // JSON array or comma-separated kind ids.
         if (stored.StartsWith('[') && stored.EndsWith(']'))
         {
            string inner = stored[1..^1].Trim();
            if (string.IsNullOrEmpty(inner))
            {
               return Strings.EnumValue_None;
            }

            string[] kinds = [.. inner
               .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
               .Select(static p => p.Trim().Trim('"'))];
            return string.Join(", ", kinds.Select(_alertKindLabel));
         }

         return _formatFlags(stored, _alertKindLabel);
      }

      private static string _formatTheme(string stored)
         => stored switch
         {
            ThemePreferences.SystemCode => Strings.EnumValue_Theme_System,
            ThemePreferences.LightCode => Strings.EnumValue_Theme_Light,
            ThemePreferences.DarkCode => Strings.EnumValue_Theme_Dark,
            _ => _isFollowApp(stored) ? Strings.EnumValue_FollowApp : stored,
         };

      private static string _formatAccent(string stored)
         => AccentPreferences.IsOverride(stored)
            ? AccentPreferences.GetOptionOrDefault(stored).DisplayName
            : _isFollowApp(stored) ? Strings.EnumValue_FollowApp : stored;

      private static string _formatLanguage(string stored)
         => stored is LocalizationService.SystemCode
            ? Strings.EnumValue_Theme_System
            : _isFollowApp(stored) ? Strings.EnumValue_FollowApp : stored;

      // Core now persists ISettings.FollowAppCode; older logs used "(app)".
      private static bool _isFollowApp(string stored)
         => stored is ISettings.FollowAppCode or "(app)";

      private static string _formatImportExportError(string stored)
         => stored is nameof(ImportExportError.None) or "0"
            ? Strings.EnumValue_ImportExportError_None
            : Strings.Get($"{IMPORT_EXPORT_ERROR_PREFIX}{stored}");

      private static string _formatFlags(string stored, Func<string, string> labelForMember)
      {
         string[] parts = stored.Contains(',', StringComparison.Ordinal)
            ? stored.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [stored.Trim()];

         return string.Join(", ", parts.Select(labelForMember));
      }

      private static string _accountOptionLabel(string memberName)
         => memberName switch
         {
            nameof(AccountOption.None) => Strings.EnumValue_None,
            nameof(AccountOption.WarnIfPasswordLeaked) => Strings.Label_WarnPasswordLeak,
            nameof(AccountOption.WarnIfDuplicatedPassword) => Strings.Label_WarnDuplicatedPassword,
            nameof(AccountOption.WarnIfWeakPassword) => Strings.Label_WarnWeakPassword,
            _ => Strings.Get($"{ACCOUNT_OPTION_PREFIX}{memberName}"),
         };

      private static string _alertKindLabel(string kind)
         => kind switch
         {
            AlertKinds.ActivityReview => Strings.Label_NotifyActivityReview,
            AlertKinds.PasswordUpdateReminder => Strings.Label_NotifyPasswordUpdateReminder,
            AlertKinds.DuplicatedPasswords => Strings.Label_NotifyDuplicatedPasswords,
            AlertKinds.PasswordLeaked => Strings.Label_NotifyPasswordLeaked,
            AlertKinds.VaultSecuritySettings or AlertKinds.HostSecuritySettings => Strings.Label_NotifySecuritySettings,
            AlertKinds.InsufficientPasskeys => Strings.Label_NotifyInsufficientPasskeys,
            AlertKinds.WeakPasskey => Strings.Label_NotifyWeakPasskey,
            AlertKinds.PasskeyLeaked => Strings.Label_NotifyPasskeyLeaked,
            AlertKinds.WeakAccountPassword => Strings.Label_NotifyWeakAccountPassword,
            AlertKinds.PasskeyReusedAsAccountPassword => Strings.Label_NotifyPasskeyReusedAsAccountPassword,
            _ => Strings.Get($"{ALERT_KIND_PREFIX}{kind}"),
         };
   }
}
