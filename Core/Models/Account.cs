using System.ComponentModel;
using System.Text.Json.Serialization;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// Account stored under a <see cref="Service"/>. Explicit interface members
   /// go through <see cref="IUserHost.Touch{T}"/> so a read resets the session
   /// timer and through autosave so a write is persisted after a short debounce.
   /// </summary>
   internal sealed class Account : IAccount, IJsonOnDeserialized
   {
      #region IAccount interface explicit Internal

      string IItem.ItemId => Host.Touch(ItemId);

      IDatabase IItem.Database => Host.AsDatabase;

      IService IAccount.Service => Host.Touch(Service);

      string IAccount.Label
      {
         get => Host.Touch(Label);
         set => Host.AutoSave.UpdateValue(ItemId,
            fieldName: nameof(Label),
            needsReview: false,
            oldValue: Label,
            newValue: value,
            readableValue: value,
            apply: x => Label = x);
      }

      IEnumerable<IIdentifier> IAccount.Identifiers
      {
         get => Host.Touch(Identifiers);
         set => Host.AutoSave.UpdateValue(ItemId,
            fieldName: nameof(Identifiers),
            needsReview: true,
            oldValue: Identifiers,
            newValue: _toIdentifierList(value),
            readableValue: $"({string.Join(", ", value.Select(x => x.Value))})",
            apply: x => Identifiers = x);
      }

      string IAccount.Password
      {
         get => Host.Touch(Password);
         set
         {
            if (!string.IsNullOrEmpty(value)
               && Password != value)
            {
               // A new history, stored with the password it ends with: a save on
               // another thread may be reading the current one.
               Dictionary<DateTime, IProtectedSecret> passwords = new(Passwords)
               {
                  [_newPasswordDate()] = _protectSecret(value),
               };

               if (Service.User.Settings.NumberOfOldPasswordToKeep > 0)
               {
                  DateTime[] datesToRemove = [.. passwords.Keys
                     .OrderBy(x => x)
                     .Take(passwords.Count > Service.User.Settings.NumberOfOldPasswordToKeep
                        ? passwords.Count - Service.User.Settings.NumberOfOldPasswordToKeep
                        : 0)];

                  foreach (DateTime dateToRemove in datesToRemove)
                  {
                     _ = passwords.Remove(dateToRemove);
                  }
               }

               Host.AutoSave.UpdateValue(ItemId,
                  fieldName: nameof(Password),
                  needsReview: true,
                  oldValue: Passwords,
                  newValue: passwords,
                  readableValue: string.Empty,
                  apply: x =>
                  {
                     Password = value;
                     Passwords = x;
                  });
            }
         }
      }

      Dictionary<DateTime, string> IAccount.Passwords => Passwords.ToDictionary(x => x.Key, x => x.Value.Reveal());

      string IAccount.Notes
      {
         get => Host.Touch(Notes);
         set => Host.AutoSave.UpdateValue(ItemId,
            fieldName: nameof(Notes),
            needsReview: false,
            oldValue: Notes,
            newValue: value,
            readableValue: string.Empty,
            apply: x => Notes = x);
      }

      int IAccount.PasswordUpdateReminderDelay
      {
         get => Host.Touch(PasswordUpdateReminderDelay);
         set
         {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, IAccount.MaxPasswordUpdateReminderDelay);

            Host.AutoSave.UpdateValue(ItemId,
               fieldName: nameof(PasswordUpdateReminderDelay),
               needsReview: false,
               oldValue: PasswordUpdateReminderDelay,
               newValue: value,
               readableValue: $"{value}",
               apply: x => PasswordUpdateReminderDelay = x);
         }
      }

      AccountOption IAccount.Options
      {
         get => Host.Touch(Options);
         set => Host.AutoSave.UpdateValue(ItemId,
            fieldName: nameof(Options),
            needsReview: false,
            oldValue: Options,
            newValue: value,
            readableValue: value.ToString(),
            apply: x => Options = x);
      }

      #endregion

      internal IUserHost Host => Service.User.Host;

      public string ItemId { get; set; } = string.Empty;

      private Service? _service;
      internal Service Service
      {
         get => _service ?? throw new NullValueException(nameof(Service));
         set => _service = value;
      }

      // A null label or note is empty: earlier versions imported and saved them,
      // and the vault could not be shown any more. See also _withoutNulls.
      public string Label { get; set => field = value ?? string.Empty; } = string.Empty;
      public List<Identifier> Identifiers { get; set; } = [];

      [JsonIgnore]
      public string Password
      {
         get => _password.Reveal();
         set => _password = _protectSecret(value);
      }

      [JsonPropertyName("Password")]
      public IProtectedSecret PasswordSecret
      {
         get => _password;
         set => _password = value ?? PlaintextSecret.Wrap(string.Empty);
      }

      private IProtectedSecret _password = PlaintextSecret.Wrap(string.Empty);

      public Dictionary<DateTime, IProtectedSecret> Passwords { get; set; } = [];
      public string Notes { get; set => field = value ?? string.Empty; } = string.Empty;
      public int PasswordUpdateReminderDelay { get; set; }
      public AccountOption Options { get; set; }
         = AccountOption.WarnIfPasswordLeaked
         | AccountOption.WarnIfWeakPassword
         | AccountOption.WarnIfDuplicatedPassword;

      internal bool PasswordExpired
      {
         get
         {
            // No reminder configured, or no dated history yet (e.g. a bad import
            // path that set Password without seeding Passwords): treat as fresh.
            if (PasswordUpdateReminderDelay <= 0
               || Passwords.Count == 0)
            {
               return false;
            }

            // AddMonths throws past DateTime.MaxValue: a far-future date in the
            // history (clock change, crafted file) means "not due".
            int months = Math.Min(PasswordUpdateReminderDelay, IAccount.MaxPasswordUpdateReminderDelay);
            DateTime lastChange = Passwords.Keys.Max();
            return lastChange <= DateTime.MaxValue.AddMonths(-months)
               && DateTime.Now > lastChange.AddMonths(months);
         }
      }

      internal bool PasswordLeaked { get; set; }

      internal void Apply(Change change)
      {
         switch (change.ActionType)
         {
            case ActivityEventType.ItemUpdated:
               switch (change.FieldName)
               {
                  case nameof(Label):
                     Label = change.NewValue.DeserializeToText(Host.SerializationCenter);
                     break;
                  case nameof(Identifiers):
                     Identifiers = [.. change.NewValue.DeserializeTo<Identifier[]>(Host.SerializationCenter)];
                     break;
                  case nameof(Notes):
                     Notes = change.NewValue.DeserializeToText(Host.SerializationCenter);
                     break;
                  case nameof(Password):
                     Passwords = _withoutNulls(change.NewValue.DeserializeTo<Dictionary<DateTime, IProtectedSecret>>(Host.SerializationCenter), _password);
                     Password = Passwords.Count != 0 ? Passwords[Passwords.Keys.Max()].Reveal() : string.Empty;
                     break;
                  case nameof(PasswordUpdateReminderDelay):
                     PasswordUpdateReminderDelay = Math.Clamp(change.NewValue.DeserializeTo<int>(Host.SerializationCenter), 0, IAccount.MaxPasswordUpdateReminderDelay);
                     break;
                  case nameof(Options):
                     Options = change.NewValue.DeserializeTo<AccountOption>(Host.SerializationCenter);
                     break;
                  default:
                     throw new InvalidDataException("FieldName not valid");
               }
               break;
            default:
               throw new InvalidEnumArgumentException(nameof(change.ActionType), (int)change.ActionType, typeof(ActivityEventType));
         }
      }

      public override string ToString() => $"{Label} ({string.Join(", ", Identifiers.Select(x => x.Value))})".Trim();

      public bool HasChanged() => Host.HasPendingChanges(ItemId);

      void IJsonOnDeserialized.OnDeserialized() => Passwords = _withoutNulls(Passwords, _password);

      // Earlier versions imported and saved a history that holds null. The latest
      // date marks the current password: a null one there takes it, or an undo
      // would bring an older password back. Any other null one is left out.
      private static Dictionary<DateTime, IProtectedSecret> _withoutNulls(Dictionary<DateTime, IProtectedSecret> passwords, IProtectedSecret current)
      {
         if (!passwords.ContainsValue(null!))
         {
            return passwords;
         }

         DateTime last = passwords.Keys.Max();
         Dictionary<DateTime, IProtectedSecret> kept = passwords.Where(static x => x.Value is not null).ToDictionary();
         _ = kept.TryAdd(last, current);
         return kept;
      }

      // The latest date marks the current password: a replay picks it (see
      // Apply), and the retention drops the earliest ones first. A clock that went
      // back since the last change must not date the new password before it.
      private DateTime _newPasswordDate()
      {
         DateTime now = DateTime.Now;

         if (Passwords.Count == 0)
         {
            return now;
         }

         DateTime last = Passwords.Keys.Max();
         return now > last || last == DateTime.MaxValue ? now : last.AddTicks(1);
      }

      private IProtectedSecret _protectSecret(string? secret)
         => _service is not null
            ? Host.SecretMemoryProtector.Protect(secret)
            : PlaintextSecret.Wrap(secret);

      private static List<Identifier> _toIdentifierList(IEnumerable<IIdentifier> identifiers)
         => [.. identifiers.Select(x => x as Identifier ?? new Identifier(x.Type, x.Value))];
   }
}
