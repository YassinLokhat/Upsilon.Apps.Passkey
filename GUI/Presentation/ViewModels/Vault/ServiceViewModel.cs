using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   internal sealed class ServiceViewModel : ObservableObject, IDisposable
   {
      public readonly IService Service;

      private readonly Dictionary<string, AccountViewModel> _accountViewModelsById = new(StringComparer.Ordinal);

      public string ServiceDisplay => $"{(Service.HasChanged() ? "* " : string.Empty)}{Service.ServiceName}";

      public string ServiceId => Strings.Format(nameof(Strings.Msg_ServiceId), Service.ItemId);

      /// <summary>Unsaved-change dot in the services list.</summary>
      public bool HasUnsavedChanges => Service.HasChanged();

      /// <summary>"edited" tag next to the service notes.</summary>
      public bool IsNotesChanged => Service.HasChanged(nameof(Notes));

      /// <summary>Number of accounts, shown in the services list and the accounts caption.</summary>
      public int AccountCount => Accounts.Count;

      /// <summary>
      /// "Needs attention" dot: one of this service's accounts is in a notified
      /// account alert (weak, reused, leaked, due for change). Set by the vault
      /// view model from the alert broker's payloads.
      /// </summary>
      public bool NeedsAttention
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               OnPropertyChanged(nameof(StatusText));
            }
         }
      }

      /// <summary>The row's dots in words, for screen readers (AutomationProperties.ItemStatus).</summary>
      public string StatusText => string.Join(", ", new[]
      {
         HasUnsavedChanges ? Strings.Label_StatusUnsaved : null,
         NeedsAttention ? Strings.Label_StatusAttention : null,
      }.Where(static x => x is not null));

      public AccountViewModel? SelectedAccount
      {
         get;
         set => SetProperty(ref field, value);
      }

      public ICommand AddAccountCommand { get; }
      public ICommand DeleteAccountCommand { get; }
      public ICommand OpenUrlCommand { get; }
      public ICommand ViewActivitiesCommand { get; }
      public ICommand MoveAccountUpCommand { get; }
      public ICommand MoveAccountDownCommand { get; }

      public FieldVisualState ServiceNameState => FieldVisualStateHelper.FromChanged(Service.HasChanged(nameof(ServiceName)));
      /// <summary>
      /// The name as last read or written for the user. Alert subtitles use it, so
      /// rebuilding them after a background scan reads nothing from the vault and
      /// does not count as activity (which would hold off auto-logout).
      /// </summary>
      internal string KnownName { get; private set; }

      public string ServiceName
      {
         get => KnownName = Service.ServiceName;
         set
         {
            if (Service.ServiceName != value)
            {
               Service.ServiceName = value;
               KnownName = value;
               _notify(nameof(ServiceName));
            }
         }
      }

      public FieldVisualState UrlState => FieldVisualStateHelper.FromChanged(Service.HasChanged(nameof(Url)));
      public string Url
      {
         get => Service.Url?.OriginalString ?? string.Empty;
         set
         {
            if (Service.Url?.OriginalString == value)
            {
               return;
            }

            // Empty clears. Absolute non-http(s) schemes are refused. Incomplete
            // relative values are kept so PropertyChanged typing still works;
            // OpenUrl re-validates with the http(s) allowlist.
            if (string.IsNullOrWhiteSpace(value))
            {
               Service.Url = null;
            }
            else if (Uri.TryCreate(value, UriKind.Absolute, out Uri? absolute))
            {
               if (!ServiceUrlHelper.IsAllowedScheme(absolute))
               {
                  return;
               }

               Service.Url = absolute;
            }
            else if (Uri.TryCreate(value, UriKind.RelativeOrAbsolute, out Uri? partial))
            {
               Service.Url = partial;
            }
            else
            {
               return;
            }

            _notify(nameof(Url));
         }
      }

      public FieldVisualState NotesState => FieldVisualStateHelper.FromChanged(Service.HasChanged(nameof(Notes)));
      public string Notes
      {
         get => Service.Notes;
         set
         {
            if (Service.Notes != value)
            {
               Service.Notes = value;
               _notify(nameof(Notes));
            }
         }
      }

      public ObservableCollection<AccountViewModel> Accounts { get; } = [];

      private void _notify(string propertyName)
      {
         OnPropertyChanged(propertyName);
         OnPropertyChanged($"{propertyName}State");
         OnPropertyChanged(nameof(ServiceDisplay));
         OnPropertyChanged(nameof(HasUnsavedChanges));
         OnPropertyChanged(nameof(StatusText));
         OnPropertyChanged(nameof(IsNotesChanged));
         OnPropertyChanged(nameof(AccountCount));
      }

      public ServiceViewModel(IService service)
      {
         Service = service;
         KnownName = service.ServiceName;
         _syncAccountViewModels();

         AddAccountCommand = new AsyncRelayCommand(_addAccountAsync);
         DeleteAccountCommand = new AsyncRelayCommand(_deleteAccountAsync);
         OpenUrlCommand = new AsyncRelayCommand(_openUrlAsync);
         ViewActivitiesCommand = new AsyncRelayCommand(() => AccountViewModel.ShowActivitiesAsync(Service.ItemId));
         MoveAccountUpCommand = new RelayCommand(_moveAccountUp);
         MoveAccountDownCommand = new RelayCommand(_moveAccountDown);
      }

      public void OnLanguageChanged()
      {
         OnPropertyChanged(nameof(ServiceId));
         foreach (AccountViewModel account in _accountViewModelsById.Values)
         {
            account.OnLanguageChanged();
         }
      }

      public void OnThemeChanged()
      {
         OnPropertyChanged(nameof(ServiceNameState));
         OnPropertyChanged(nameof(UrlState));
         OnPropertyChanged(nameof(NotesState));

         foreach (AccountViewModel account in _accountViewModelsById.Values)
         {
            account.OnThemeChanged();
         }
      }

      /// <summary>
      /// Re-reads service/account fields after an external model change (Undo/Redo).
      /// </summary>
      public void SyncFromModel()
      {
         KnownName = Service.ServiceName;
         _syncAccountViewModels();

         foreach (AccountViewModel account in _accountViewModelsById.Values)
         {
            account.SyncFromModel();
         }

         _notify(string.Empty);
      }

      /// <summary>
      /// Applies list filters to visible accounts. With a concrete type filter, an empty match stays empty;
      /// with All, a service-level text hit with no account match still shows every account.
      /// </summary>
      /// <summary>
      /// True when <paramref name="account"/> is one of this service's accounts.
      /// Compared by reference against the view models already held, so nothing is
      /// read from the vault (no Touch).
      /// </summary>
      internal bool Holds(IAccount account)
         => _accountViewModelsById.Values.Any(x => ReferenceEquals(x.Account, account));

      public void ApplyFilters(string identifierFilter, string textFilter, bool changedItemsOnly, IdentifierType identifierTypeFilter)
      {
         _syncAccountViewModels();

         IAccount[] matching = [.. Service.Accounts.Where(x => x.MeetsFilterConditions(identifierFilter, textFilter, changedItemsOnly, identifierTypeFilter))];
         // Preserve prior behavior for text-only global hits on the service: if no account
         // matched, still list all accounts. When a type filter is active, keep the empty set.
         IAccount[] toShow = matching.Length != 0 || identifierTypeFilter != IdentifierViewModel.AllIdentifierType
            ? matching
            : [.. Service.Accounts];
         HashSet<string> visibleIds = [.. toShow.Select(x => x.ItemId)];

         string? selectedId = SelectedAccount?.Account.ItemId;

         Accounts.Clear();

         foreach (IAccount account in Service.Accounts.Where(x => visibleIds.Contains(x.ItemId)))
         {
            Accounts.Add(_accountViewModelsById[account.ItemId]);
         }

         SelectedAccount = selectedId is not null
            ? Accounts.FirstOrDefault(x => x.Account.ItemId == selectedId) ?? Accounts.FirstOrDefault()
            : Accounts.FirstOrDefault();

         OnPropertyChanged(nameof(AccountCount));
      }

      public async Task<AccountViewModel?> AddAccountAsync()
      {
         IIdentifier? identifier = AppServices.Dialogs is { } dialogs
            ? await dialogs.ShowAsync(new InsertIdentifierRequest(AccountViewModel.IdentifierAutoCompleteList, null)).ConfigureAwait(true)
            : null;

         if (identifier is null)
         {
            return null;
         }

         IAccount account = Service.AddAccount(
         [
            new Identifier(identifier),
         ]);

         _syncAccountViewModels();
         AccountViewModel accountViewModel = _accountViewModelsById[account.ItemId];

         // At the end, as in the service: MoveAccount and Undo go by that order.
         if (!Accounts.Contains(accountViewModel))
         {
            Accounts.Add(accountViewModel);
         }

         _notify(string.Empty);
         AppServices.Session.Database?.RefreshAlerts();

         return accountViewModel;
      }

      public int DeleteAccount(AccountViewModel accountViewModel)
      {
         int index = Accounts.IndexOf(accountViewModel);

         _ = Accounts.Remove(accountViewModel);
         Service.DeleteAccount(accountViewModel.Account);
         _removeAccountViewModel(accountViewModel.Account.ItemId, accountViewModel);

         _notify(string.Empty);
         AppServices.Session.Database?.RefreshAlerts();

         return index < Accounts.Count ? index : Accounts.Count - 1;
      }

      private void _syncAccountViewModels()
      {
         // The first account holding an ItemId owns its view model.
         Dictionary<string, IAccount> live = new(StringComparer.Ordinal);
         foreach (IAccount account in Service.Accounts)
         {
            _ = live.TryAdd(account.ItemId, account);
         }

         foreach ((string id, AccountViewModel accountViewModel) in _accountViewModelsById.ToList())
         {
            if (!live.TryGetValue(id, out IAccount? account))
            {
               _removeAccountViewModel(id, accountViewModel);
            }
            else if (!ReferenceEquals(accountViewModel.Account, account))
            {
               // Undo/Redo of a reorder rebuilds the accounts under the same
               // ItemIds: a view model left on the old instance would edit an
               // account that is no longer in the vault, and Save would drop
               // the edit.
               _replaceAccountViewModel(id, accountViewModel, account);
            }
         }

         foreach ((string id, IAccount account) in live)
         {
            if (!_accountViewModelsById.ContainsKey(id))
            {
               _ = _addAccountViewModel(id, account);
            }
         }
      }

      private AccountViewModel _addAccountViewModel(string id, IAccount account)
      {
         AccountViewModel accountViewModel = new(account);
         accountViewModel.PropertyChanged += _accountViewModel_PropertyChanged;
         _accountViewModelsById[id] = accountViewModel;
         return accountViewModel;
      }

      private void _replaceAccountViewModel(string id, AccountViewModel stale, IAccount account)
      {
         AccountViewModel fresh = _addAccountViewModel(id, account);

         int index = Accounts.IndexOf(stale);
         if (index >= 0)
         {
            Accounts[index] = fresh;
         }

         if (ReferenceEquals(SelectedAccount, stale))
         {
            SelectedAccount = fresh;
         }

         stale.PropertyChanged -= _accountViewModel_PropertyChanged;
         stale.Dispose();
      }

      private void _removeAccountViewModel(string id, AccountViewModel accountViewModel)
      {
         accountViewModel.PropertyChanged -= _accountViewModel_PropertyChanged;
         accountViewModel.Dispose();
         _ = _accountViewModelsById.Remove(id);
      }

      private void _accountViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
      {
         _notify(string.Empty);
      }

      private static IDialogService _dialogs
         => AppServices.Dialogs ?? throw new InvalidOperationException("No dialog service registered.");

      private async Task _addAccountAsync()
      {
         AccountViewModel? accountViewModel = await AddAccountAsync().ConfigureAwait(true);

         if (accountViewModel is not null)
         {
            SelectedAccount = accountViewModel;
         }
      }

      private async Task _deleteAccountAsync()
      {
         if (SelectedAccount is not { } accountViewModel
            || await _dialogs.ConfirmAsync(
               Strings.Format(nameof(Strings.Msg_DeleteAccount), accountViewModel.AccountDisplay),
               Strings.Title_DeleteAccount).ConfigureAwait(true) != DialogResult.Yes)
         {
            return;
         }

         int index = DeleteAccount(accountViewModel);
         SelectedAccount = index >= 0 && index < Accounts.Count ? Accounts[index] : null;
      }

      private async Task _openUrlAsync()
      {
         if (string.IsNullOrWhiteSpace(Url))
         {
            return;
         }

         switch (ServiceUrlHelper.ClassifyForOpen(Url))
         {
            case ServiceUrlHelper.OpenDisposition.Rejected:
               await _dialogs.ErrorAsync(Strings.Msg_UrlSchemeNotAllowed, Strings.Title_OpenUrl).ConfigureAwait(true);
               return;

            case ServiceUrlHelper.OpenDisposition.RequiresHttpConfirmation:
               if (await _dialogs.ConfirmAsync(
                     Strings.Format(nameof(Strings.Msg_OpenHttpUrlConfirm), Url),
                     Strings.Title_OpenUrl,
                     DialogButtons.YesNo,
                     DialogIcon.Warning).ConfigureAwait(true)
                  != DialogResult.Yes)
               {
                  return;
               }

               break;

            case ServiceUrlHelper.OpenDisposition.OpenDirect:
               break;
         }

         if (!ServiceUrlHelper.TryCreateAllowedUri(Url, out Uri? uri) || uri is null)
         {
            return;
         }

         if (AppServices.Launcher is { } launcher)
         {
            await launcher.OpenUriAsync(uri).ConfigureAwait(true);
         }
      }

      private void _moveAccountUp()
      {
         if (SelectedAccount is null)
         {
            return;
         }

         int index = Accounts.IndexOf(SelectedAccount);
         if (MoveAccount(index, index - 1))
         {
            SelectedAccount = Accounts[index - 1];
         }
      }

      private void _moveAccountDown()
      {
         if (SelectedAccount is null)
         {
            return;
         }

         int index = Accounts.IndexOf(SelectedAccount);
         if (MoveAccount(index, index + 1))
         {
            SelectedAccount = Accounts[index + 1];
         }
      }

      /// <summary>
      /// Swaps two of the listed accounts. Accounts hidden by the filters keep
      /// their place in the service: only the places the listed accounts hold
      /// change hands. Returns <see langword="false"/> for an index out of the
      /// list, or when the list no longer matches the service (nothing moves).
      /// </summary>
      public bool MoveAccount(int oldIndex, int newIndex)
      {
         if (oldIndex < 0
            || oldIndex >= Accounts.Count
            || newIndex < 0
            || newIndex >= Accounts.Count)
         {
            return false;
         }

         IAccount[] accounts = [.. Service.Accounts];
         HashSet<IAccount> listed = new(Accounts.Select(x => x.Account), ReferenceEqualityComparer.Instance);
         int[] listedPlaces = [.. Enumerable.Range(0, accounts.Length).Where(i => listed.Contains(accounts[i]))];

         if (listedPlaces.Length != Accounts.Count)
         {
            return false;
         }

         (Accounts[newIndex], Accounts[oldIndex]) = (Accounts[oldIndex], Accounts[newIndex]);

         for (int i = 0; i < listedPlaces.Length; i++)
         {
            accounts[listedPlaces[i]] = Accounts[i].Account;
         }

         Service.Accounts = accounts;

         _notify("Account");

         return true;
      }

      /// <summary>Releases the account view models (they listen to the alert broker).</summary>
      public void Dispose()
      {
         foreach ((string id, AccountViewModel accountViewModel) in _accountViewModelsById.ToList())
         {
            _removeAccountViewModel(id, accountViewModel);
         }
      }

      public override string ToString() => $"{(Service.HasChanged() ? "* " : string.Empty)}{Service}";
   }
}
