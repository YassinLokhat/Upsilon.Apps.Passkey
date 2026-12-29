using System.ComponentModel;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// A site/app grouping accounts. Item ids are prefixed <c>S</c>.
   /// </summary>
   internal sealed class Service : IService
   {
      #region IService interface explicit Internal

      string IItem.ItemId => Host.Touch(ItemId);

      IDatabase IItem.Database => Host.AsDatabase;

      IUser IService.User => Host.Touch(User);

      IEnumerable<IAccount> IService.Accounts
      {
         get => Host.Touch(Accounts);
         set => Host.AutoSave.UpdateValue(ItemId,
            fieldName: nameof(Accounts),
            needsReview: false,
            oldValue: Accounts,
            newValue: _toAccountList(value),
            readableValue: $"({string.Join(", ", value.Select(x => x.ToString()))})",
            apply: x => Accounts = x);
      }

      string IService.ServiceName
      {
         get => Host.Touch(ServiceName);
         set => Host.AutoSave.UpdateValue(ItemId,
            fieldName: nameof(ServiceName),
            needsReview: true,
            oldValue: ServiceName,
            newValue: value,
            readableValue: value,
            apply: x => ServiceName = x);
      }

      Uri? IService.Url
      {
         get
         {
            string raw = Host.Touch(Url);
            return string.IsNullOrWhiteSpace(raw) ? null : Uri.TryCreate(raw, UriKind.RelativeOrAbsolute, out Uri? uri) ? uri : null;
         }
         set
         {
            // Absolute non-http(s) schemes are refused in Core (not only WPF open).
            // Relative values remain allowed while the user is still typing.
            string stored = string.Empty;
            if (value is not null)
            {
               stored = value.IsAbsoluteUri && !ServiceUrlHelper.IsAllowedScheme(value) ? string.Empty : value.OriginalString;
            }

            Host.AutoSave.UpdateValue(ItemId,
               fieldName: nameof(Url),
               needsReview: false,
               oldValue: Url,
               newValue: stored,
               readableValue: stored,
               apply: x => Url = x);
         }
      }

      string IService.Notes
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

      public IAccount AddAccount(string label, IEnumerable<IIdentifier> identifiers, string password)
      {
         Account account = new()
         {
            Service = this,
            ItemId = ItemIdFactory.New(ItemIdFactory.AccountPrefix, Host.CryptographyCenter),
            Label = label,
            Identifiers = _toIdentifierList(identifiers),
            Password = password,
         };

         // Before the account joins the vault: a save on another thread may read
         // it from then on.
         Dictionary<DateTime, IProtectedSecret> oldPasswords = [];
         if (!string.IsNullOrEmpty(password))
         {
            account.Passwords[DateTime.Now] = Host.SecretMemoryProtector.Protect(password);
         }

         Host.AutoSave.AddValue(ItemId, readableValue: account.ToString(), needsReview: false, account, apply: x => Accounts.Add(x));

         // Seed autosave with the Passwords dictionary shape (not a plaintext string).
         Host.AutoSave.UpdateValue(account.ItemId,
            fieldName: nameof(account.Password),
            needsReview: true,
            oldValue: oldPasswords,
            newValue: account.Passwords,
            readableValue: string.Empty,
            apply: x => account.Passwords = x,
            undoable: false);

         return account;
      }

      public IAccount AddAccount(string label, IEnumerable<IIdentifier> identifiers)
      {
         return AddAccount(label, identifiers, password: string.Empty);
      }

      public IAccount AddAccount(IEnumerable<IIdentifier> identifiers, string password)
      {
         return AddAccount(label: string.Empty, identifiers, password);
      }

      public IAccount AddAccount(IEnumerable<IIdentifier> identifiers)
      {
         return AddAccount(label: string.Empty, identifiers, password: string.Empty);
      }

      void IService.DeleteAccount(IAccount account)
      {
         Account accountToRemove = Accounts.FirstOrDefault(x => x.ItemId == account.ItemId)
            ?? throw new KeyNotFoundException($"The {account}' was not found into the {this}'s accounts list");

         Host.AutoSave.DeleteValue(ItemId, readableValue: accountToRemove.ToString(), needsReview: true, accountToRemove, apply: x =>
         {
            int position = Accounts.IndexOf(x);
            _ = Accounts.Remove(x);
            return position;
         });
      }

      #endregion

      internal IUserHost Host => User.Host;

      public string ItemId { get; set; } = string.Empty;

      internal User User
      {
         get => field ?? throw new NullValueException(nameof(User));
         set
         {
            field = value;

            foreach (Account account in Accounts)
            {
               account.Service = this;
            }
         }
      }

      public List<Account> Accounts { get; set; } = [];

      public string ServiceName { get; set; } = string.Empty;
      public string Url { get; set; } = string.Empty;

      // A null one is empty: earlier versions imported and saved it, and the vault
      // could not be shown any more.
      public string Notes { get; set => field = value ?? string.Empty; } = string.Empty;

      public IAccount AddAccount(string label, IEnumerable<IIdentifier> identifiers, string password, Dictionary<DateTime, IProtectedSecret> passwords)
      {
         Account account = new()
         {
            Service = this,
            ItemId = ItemIdFactory.New(ItemIdFactory.AccountPrefix, Host.CryptographyCenter),
            Label = label,
            Identifiers = _toIdentifierList(identifiers),
            Password = password,
            Passwords = passwords,
         };

         // CSV/import paths often supply a current password with an empty history
         // dictionary. Seed one dated entry so PasswordExpired and retention work.
         Dictionary<DateTime, IProtectedSecret> oldPasswords = [];
         if (account.Passwords.Count == 0
            && !string.IsNullOrEmpty(password))
         {
            account.Passwords[DateTime.Now] = Host.SecretMemoryProtector.Protect(password);
         }

         Host.AutoSave.AddValue(ItemId, readableValue: account.ToString(), needsReview: false, account, apply: x => Accounts.Add(x));

         Host.AutoSave.UpdateValue(account.ItemId,
            fieldName: nameof(account.Password),
            needsReview: false,
            oldValue: oldPasswords,
            newValue: account.Passwords,
            readableValue: string.Empty,
            apply: x => account.Passwords = x,
            undoable: false);

         return account;
      }

      internal void Apply(Change change)
      {
         switch (change.ActionType)
         {
            case ActivityEventType.ItemUpdated:
               switch (change.FieldName)
               {
                  case nameof(ServiceName):
                     ServiceName = change.NewValue.DeserializeTo<string>(Host.SerializationCenter);
                     break;
                  case nameof(Url):
                     Url = change.NewValue.DeserializeTo<string>(Host.SerializationCenter);
                     break;
                  case nameof(Notes):
                     Notes = change.NewValue.DeserializeToText(Host.SerializationCenter);
                     break;
                  case nameof(Accounts):
                     Accounts = change.NewValue.DeserializeTo<List<Account>>(Host.SerializationCenter);
                     foreach (Account account in Accounts)
                     {
                        account.Service = this;
                     }
                     break;
                  default:
                     throw new InvalidDataException("FieldName not valid");
               }
               break;
            case ActivityEventType.ItemAdded:
               Account accountToAdd = change.NewValue.DeserializeTo<Account>(Host.SerializationCenter);
               accountToAdd.Service = this;
               Accounts.Insert(change.PositionIn(Accounts.Count), accountToAdd);
               break;
            case ActivityEventType.ItemDeleted:
               Account accountToDelete = change.NewValue.DeserializeTo<Account>(Host.SerializationCenter);
               _ = Accounts.RemoveAll(x => x.ItemId == accountToDelete.ItemId);
               break;
            default:
               throw new InvalidEnumArgumentException(nameof(change.ActionType), (int)change.ActionType, typeof(ActivityEventType));
         }
      }

      public override string ToString() => ServiceName;

      public bool HasChanged() => Host.HasPendingChanges(ItemId) || Accounts.Any(x => x.HasChanged());

      private static List<Identifier> _toIdentifierList(IEnumerable<IIdentifier> identifiers)
         => [.. identifiers.Select(x => x as Identifier ?? new Identifier(x.Type, x.Value))];

      private static List<Account> _toAccountList(IEnumerable<IAccount> accounts)
         => [.. accounts.Where(x => x is Account).Select(x => (Account)x)];
   }
}
