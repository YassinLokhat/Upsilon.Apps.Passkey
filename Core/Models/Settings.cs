using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// Per-user timeouts and which warning kinds to surface.
   /// Stored on the user; edits go through autosave.
   /// </summary>
   /// <remarks>
   /// Every access to the owning <see cref="User"/> goes through the few private
   /// helpers below, so the two types stay loosely coupled.
   /// </remarks>
   internal sealed class Settings : ISettings
   {
      #region ISettings interface explicit Internal

      int ISettings.LogoutTimeout
      {
         get => _read(LogoutTimeout);
         set => _write(nameof(LogoutTimeout), needsReview: false, LogoutTimeout, _checked(value, ISettings.MaxLogoutTimeout), $"{value}", x => LogoutTimeout = x);
      }

      int ISettings.CleaningClipboardTimeout
      {
         get => _read(CleaningClipboardTimeout);
         set => _write(nameof(CleaningClipboardTimeout), needsReview: false, CleaningClipboardTimeout, _checked(value, ISettings.MaxCleaningClipboardTimeout), $"{value}", x => CleaningClipboardTimeout = x);
      }

      int ISettings.ShowPasswordDelay
      {
         get => _read(ShowPasswordDelay);
         set => _write(nameof(ShowPasswordDelay), needsReview: false, ShowPasswordDelay, _checked(value, ISettings.MaxShowPasswordDelay), $"{value}", x => ShowPasswordDelay = x);
      }

      int ISettings.NumberOfOldPasswordToKeep
      {
         get => _read(NumberOfOldPasswordToKeep);
         set => _write(nameof(NumberOfOldPasswordToKeep), needsReview: true, NumberOfOldPasswordToKeep, _checked(value, ISettings.MaxNumberOfOldPasswordToKeep), $"{value}", x =>
         {
            NumberOfOldPasswordToKeep = x;

            if (NumberOfOldPasswordToKeep > 0)
            {
               _trimOldPasswords();
            }
         });
      }

      int ISettings.NumberOfMonthActivitiesToKeep
      {
         get => _read(NumberOfMonthActivitiesToKeep);
         set
         {
            _write(nameof(NumberOfMonthActivitiesToKeep), needsReview: true, NumberOfMonthActivitiesToKeep, _checked(value, ISettings.MaxNumberOfMonthActivitiesToKeep), $"{value}", x => NumberOfMonthActivitiesToKeep = x);
            _host.PersistActivityLog(rebuildStringActivities: true);
         }
      }

      AlertKindList ISettings.AlertsToNotify
      {
         get => _read(AlertsToNotify);
         set => _write(nameof(AlertsToNotify), needsReview: true, AlertsToNotify, value ?? AlertKindList.Default, (value ?? AlertKindList.Default).ToString(), x => AlertsToNotify = x);
      }

      string ISettings.Language
      {
         get => _read(Language);
         set => _write(nameof(Language), needsReview: false, Language, value ?? string.Empty, string.IsNullOrEmpty(value) ? ISettings.FollowAppCode : value, x => Language = x);
      }

      string ISettings.Theme
      {
         get => _read(Theme);
         set => _write(nameof(Theme), needsReview: false, Theme, value ?? string.Empty, string.IsNullOrEmpty(value) ? ISettings.FollowAppCode : value, x => Theme = x);
      }

      string ISettings.Accent
      {
         get => _read(Accent);
         set => _write(nameof(Accent), needsReview: false, Accent, value ?? string.Empty, string.IsNullOrEmpty(value) ? ISettings.FollowAppCode : value, x => Accent = x);
      }

      #endregion

      internal User User
      {
         get => field ?? throw new NullValueException(nameof(User));
         set;
      }

      public int LogoutTimeout { get; set; }
      public int CleaningClipboardTimeout { get; set; }
      public int ShowPasswordDelay { get; set; }
      public int NumberOfOldPasswordToKeep { get; set; }
      public int NumberOfMonthActivitiesToKeep { get; set; }

      // The four below are never null: earlier versions imported and saved settings
      // that are, and the vault could not be shown any more.
      public AlertKindList AlertsToNotify { get; set => field = value ?? AlertKindList.Default; } = AlertKindList.Default;

      /// <summary>Empty = the client's default language (the one shown with no vault open).</summary>
      public string Language { get; set => field = value ?? string.Empty; } = string.Empty;

      /// <summary>Empty = the client's default theme (the one shown with no vault open).</summary>
      public string Theme { get; set => field = value ?? string.Empty; } = string.Empty;

      /// <summary>Empty = the client's default accent color (the one shown with no vault open).</summary>
      public string Accent { get; set => field = value ?? string.Empty; } = string.Empty;

      /// <summary>
      /// Brings every numeric setting back within its bounds: a negative value
      /// turns the feature off, a value above its bound takes the bound. The
      /// serializer fills the public properties directly, so a vault written by
      /// another build or by hand can hold any value.
      /// </summary>
      internal void Normalize()
      {
         LogoutTimeout = Math.Clamp(LogoutTimeout, 0, ISettings.MaxLogoutTimeout);
         CleaningClipboardTimeout = Math.Clamp(CleaningClipboardTimeout, 0, ISettings.MaxCleaningClipboardTimeout);
         ShowPasswordDelay = Math.Clamp(ShowPasswordDelay, 0, ISettings.MaxShowPasswordDelay);
         NumberOfOldPasswordToKeep = Math.Clamp(NumberOfOldPasswordToKeep, 0, ISettings.MaxNumberOfOldPasswordToKeep);
         NumberOfMonthActivitiesToKeep = Math.Clamp(NumberOfMonthActivitiesToKeep, 0, ISettings.MaxNumberOfMonthActivitiesToKeep);
      }

      /// <summary>
      /// Replays an autosaved settings change (merge on reopen), numeric values
      /// brought within their bounds. Returns <see langword="false"/> when
      /// <paramref name="fieldName"/> is not a setting.
      /// </summary>
      internal bool TryApplyChange(string fieldName, string newValue, ISerializationCenter serializationCenter)
      {
         switch (fieldName)
         {
            case nameof(LogoutTimeout):
               LogoutTimeout = Math.Clamp(newValue.DeserializeTo<int>(serializationCenter), 0, ISettings.MaxLogoutTimeout);
               return true;
            case nameof(CleaningClipboardTimeout):
               CleaningClipboardTimeout = Math.Clamp(newValue.DeserializeTo<int>(serializationCenter), 0, ISettings.MaxCleaningClipboardTimeout);
               return true;
            case nameof(ShowPasswordDelay):
               ShowPasswordDelay = Math.Clamp(newValue.DeserializeTo<int>(serializationCenter), 0, ISettings.MaxShowPasswordDelay);
               return true;
            case nameof(NumberOfOldPasswordToKeep):
               NumberOfOldPasswordToKeep = Math.Clamp(newValue.DeserializeTo<int>(serializationCenter), 0, ISettings.MaxNumberOfOldPasswordToKeep);
               return true;
            case nameof(NumberOfMonthActivitiesToKeep):
               NumberOfMonthActivitiesToKeep = Math.Clamp(newValue.DeserializeTo<int>(serializationCenter), 0, ISettings.MaxNumberOfMonthActivitiesToKeep);
               return true;
            case nameof(AlertsToNotify):
               AlertsToNotify = newValue.DeserializeTo<AlertKindList>(serializationCenter);
               return true;
            case nameof(Language):
               Language = newValue.DeserializeTo<string>(serializationCenter);
               return true;
            case nameof(Theme):
               Theme = newValue.DeserializeTo<string>(serializationCenter);
               return true;
            case nameof(Accent):
               Accent = newValue.DeserializeTo<string>(serializationCenter);
               return true;
            default:
               return false;
         }
      }

      private IUserHost _host => User.Host;

      /// <summary>
      /// Returns <paramref name="value"/>; throws when it is negative or above
      /// <paramref name="max"/>, before anything is recorded.
      /// </summary>
      private static int _checked(int value, int max)
      {
         ArgumentOutOfRangeException.ThrowIfNegative(value);
         ArgumentOutOfRangeException.ThrowIfGreaterThan(value, max);
         return value;
      }

      /// <summary>Marks vault activity and returns <paramref name="value"/>.</summary>
      private T _read<T>(T value) => _host.Touch(value);

      /// <summary>Stores the value through <paramref name="apply"/> and records the change in autosave.</summary>
      private void _write<T>(string fieldName, bool needsReview, T oldValue, T newValue, string readableValue, Action<T> apply) where T : notnull
         => _host.AutoSave.UpdateValue(User.ItemId,
            fieldName: fieldName,
            needsReview: needsReview,
            oldValue: oldValue,
            newValue: newValue,
            readableValue: readableValue,
            apply: apply);

      /// <summary>Drops the oldest passwords of every account beyond <see cref="NumberOfOldPasswordToKeep"/>.</summary>
      private void _trimOldPasswords()
      {
         IEnumerable<Account> accounts = [.. User.Services.SelectMany(x => x.Accounts).Where(x => x.Passwords.Count > NumberOfOldPasswordToKeep)];

         foreach (Account account in accounts)
         {
            IEnumerable<DateTime> datesToRemove = [.. account.Passwords.Keys
               .OrderBy(x => x)
               .Take(account.Passwords.Count - NumberOfOldPasswordToKeep)];

            foreach (DateTime dateToRemove in datesToRemove)
            {
               _ = account.Passwords.Remove(dateToRemove);
            }
         }
      }
   }
}
