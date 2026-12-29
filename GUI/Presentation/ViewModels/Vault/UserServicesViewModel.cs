using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using System.Collections.ObjectModel;
using System.Windows.Input;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;


namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   internal sealed class UserServicesViewModel : ObservableObject, IDisposable, ILanguageRefreshable, IThemeRefreshable
   {
      private static readonly TimeSpan _filterDebounce = TimeSpan.FromMilliseconds(250);

      private string _defaultTitle;
      private readonly string _userDisplayName;
      private readonly IUiTimer _titleTimer;
      private readonly IUiTimer _filterDebounceTimer;
      private readonly INavigationService _navigation;
      private readonly AppBackground? _background;
      private bool _disposed;

      public string Title
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public string UserId
      {
         get;
         private set => SetProperty(ref field, value);
      } = Strings.Format(nameof(Strings.Msg_UserId), AppServices.Session.User?.ItemId);

      public string ShowAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public AlertSeverity ShowAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public AlertSeverity ShowActivityAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public AlertSeverity ShowExpiredPasswordAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public AlertSeverity ShowDuplicatedPasswordAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public AlertSeverity ShowLeakedPasswordAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public AlertSeverity ShowWeakPasswordAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public AlertSeverity ShowSecuritySettingsAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public AlertSeverity ShowPasskeyQualityAlertsSeverity
      {
         get;
         set => SetProperty(ref field, value);
      } = AlertSeverity.Info;

      public string ShowActivityAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public string ShowExpiredPasswordAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public string ShowDuplicatedPasswordAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public string ShowLeakedPasswordAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public string ShowWeakPasswordAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public string ShowSecuritySettingsAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      public string ShowPasskeyQualityAlerts
      {
         get;
         set => SetProperty(ref field, value);
      } = string.Empty;

      /// <summary>Vault (user) name shown in the custom title bar.</summary>
      public string VaultName => _userDisplayName;

      /// <summary>Whether the bottom bar recalls the copy shortcuts: only where they exist.</summary>
      public bool ShowHotkeysHint { get; } = AppServices.Capabilities.SupportsKeyboardShortcuts;

      /// <summary>Session state for the title bar ("Session: no time limit" / time left).</summary>
      public string SessionText
      {
         get;
         private set => SetProperty(ref field, value);
      } = string.Empty;

      /// <summary>True when auto-logout is off (shown with a warning dot).</summary>
      public bool IsSessionUnlimited
      {
         get;
         private set => SetProperty(ref field, value);
      }

      /// <summary>Number of unsaved items (changed services, or 1 for user-level changes).</summary>
      public int ChangeCount
      {
         get;
         private set
         {
            if (SetProperty(ref field, value))
            {
               OnPropertyChanged(nameof(ChangeBadge));
            }
         }
      }

      /// <summary>Save button badge: "1 change" / "N changes".</summary>
      public string ChangeBadge => ChangeCount == 1
         ? Strings.Msg_ChangeOne
         : Strings.Format(nameof(Strings.Msg_ChangeMany), ChangeCount);

      /// <summary>Total notified alerts, shown on the Alerts button.</summary>
      public int AlertCount
      {
         get;
         set => SetProperty(ref field, value);
      }

      /// <summary>True when fewer passkeys than recommended protect the vault.</summary>
      public bool ShowAddPasskey
      {
         get;
         set => SetProperty(ref field, value);
      }

      /// <summary>
      /// Applies the notified alerts to what the vault shows besides the Alerts menu:
      /// the "add a passkey" offer in the title bar and the per-service "needs
      /// attention" dots.
      /// </summary>
      public void ApplyAlerts(IReadOnlyCollection<IAlert> notified)
      {
         ArgumentNullException.ThrowIfNull(notified);

         ShowAddPasskey = OfferAddPasskey(AppServices.Session.Alerts
            .GetAllAlerts(AlertKinds.InsufficientPasskeys)
            .OfType<IInsufficientPasskeysAlert>()
            .FirstOrDefault());

         IAccount[] flagged = [.. notified.OfType<IAccountsAlert>().SelectMany(static x => x.Accounts)];
         bool changed = false;
         foreach (ServiceViewModel service in _serviceViewModelsById.Values)
         {
            bool needsAttention = flagged.Any(service.Holds);
            changed |= service.NeedsAttention != needsAttention;

            // The service being fixed stays shown until another is chosen: it
            // does not vanish from under the user the moment its alert clears.
            if (AttentionOnly && service.NeedsAttention && !needsAttention
               && service.Service.ItemId == SelectedService?.Service.ItemId)
            {
               _keptServiceId = service.Service.ItemId;
            }

            service.NeedsAttention = needsAttention;
         }

         // The "needs attention" filter follows the alerts as they change.
         if (changed && AttentionOnly)
         {
            _scheduleRefresh();
         }
      }

      /// <summary>
      /// Whether the title bar offers to add a passkey: only while fewer passkeys
      /// than recommended protect the vault (known from the alert, never from the
      /// passkeys themselves).
      /// </summary>
      internal static bool OfferAddPasskey(IInsufficientPasskeysAlert? insufficient) => insufficient is not null;

      /// <summary>
      /// Subtitle for an account alert row: the services concerned, up to four,
      /// taken from the service view models already held.
      /// </summary>
      public string? ServiceNamesFor(IEnumerable<IAlert> alerts)
      {
         IAccount[] accounts = [.. alerts.OfType<IAccountsAlert>().SelectMany(static x => x.Accounts)];
         string[] names =
         [
            .. _serviceViewModelsById.Values
               .Where(service => accounts.Any(service.Holds))
               .Select(static service => service.KnownName)
               .Distinct(LocalizationService.TextComparer),
         ];

         return names.Length switch
         {
            0 => null,
            <= 4 => string.Join(" · ", names),
            _ => $"{string.Join(" · ", names.Take(4))} …",
         };
      }

      public string ServiceFilter
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _scheduleRefresh();
            }
         }
      } = string.Empty;

      public string IdentifierFilter
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _scheduleRefresh();
            }
         }
      } = string.Empty;

      /// <summary>
      /// Identifier-type filter for the services list. Defaults to <see cref="IdentifierViewModel.AllIdentifierType"/> (never persisted).
      /// </summary>
      public IdentifierType Type
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               OnPropertyChanged(nameof(TypeLabel));
               OnPropertyChanged(nameof(SelectedTypeChoice));
               _scheduleRefresh();
            }
         }
      } = IdentifierViewModel.AllIdentifierType;

      /// <summary>Glyph-only choices including All; see <see cref="IdentifierViewModel.FilterTypeChoices"/>.</summary>
      public IReadOnlyList<IdentifierTypeChoice> TypeChoices { get; } = IdentifierViewModel.FilterTypeChoices;

      /// <summary><see cref="Type"/> as an item of <see cref="TypeChoices"/>, for pickers without a value path.</summary>
      public IdentifierTypeChoice SelectedTypeChoice
      {
         get => TypeChoices.FirstOrDefault(c => c.Type == Type) ?? TypeChoices[0];
         set
         {
            if (value is not null)
            {
               Type = value.Type;
            }
         }
      }

      /// <summary>Localized tooltip for the current <see cref="Type"/>.</summary>
      public string TypeLabel => IdentifierViewModel.GetTypeLabel(Type);

      public string TextFilter
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _scheduleRefresh();
            }
         }
      } = string.Empty;

      public bool ChangedItemsOnly
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _scheduleRefresh();
            }
         }
      }

      /// <summary>
      /// Shows only the services holding an account that needs attention (a
      /// notified leaked, weak, reused or old password).
      /// </summary>
      public bool AttentionOnly
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               // Turning the filter on starts afresh: a service without an
               // alert is not kept just because it is the selected one.
               _keptServiceId = null;
               _scheduleRefresh();
            }
         }
      }

      public ObservableCollection<ServiceViewModel> Services { get; } = [];

      public ServiceViewModel? SelectedService
      {
         get;
         set => SetProperty(ref field, value);
      }

      private readonly Dictionary<string, ServiceViewModel> _serviceViewModelsById = new(StringComparer.Ordinal);

      /// <summary>
      /// The service the "needs attention" filter still shows although its alert
      /// cleared, because it was selected at that moment (the user is fixing it).
      /// </summary>
      private string? _keptServiceId;

      /// <summary>Ctrl+S: runs <see cref="SaveAsync"/>.</summary>
      public ICommand SaveCommand { get; }
      public ICommand UndoCommand { get; }
      public ICommand RedoCommand { get; }
      public ICommand UserSettingsCommand { get; }

      /// <summary>Ctrl+P: runs <see cref="GeneratePasswordIntoSelectionAsync"/>.</summary>
      public ICommand GeneratePasswordCommand { get; }
      public ICommand ShowActivitiesCommand { get; }
      public ICommand AppSettingsCommand { get; }
      public ICommand FocusFilterCommand { get; }
      public ICommand ClearFiltersCommand { get; }

      /// <summary>
      /// Ctrl+Shift+L: copies the selected identifier of the selected account.
      /// Does nothing while the vault saves.
      /// </summary>
      public ICommand CopyIdentifierCommand { get; }

      /// <summary>
      /// Ctrl+Shift+P: the selected account's <see cref="AccountViewModel.CopyPasswordCommand"/>,
      /// which commits an edit in progress first. Does nothing while the vault saves.
      /// </summary>
      public ICommand CopyPasswordCommand { get; }
      public ICommand LogoutCommand { get; }
      public ICommand AddServiceCommand { get; }
      public ICommand DeleteServiceCommand { get; }
      public ICommand ShowActivityAlertsCommand { get; }
      public ICommand ShowDuplicatedPasswordAlertsCommand { get; }
      public ICommand ShowExpiredPasswordAlertsCommand { get; }
      public ICommand ShowLeakedPasswordAlertsCommand { get; }
      public ICommand ShowWeakPasswordAlertsCommand { get; }
      public ICommand ShowSecuritySettingsAlertsCommand { get; }
      public ICommand ShowPasskeyQualityAlertsCommand { get; }

      /// <summary>
      /// Raised when <see cref="FocusFilterCommand"/> runs; the view focuses the service filter box.
      /// </summary>
      public event EventHandler? FocusFilterRequested;

      /// <summary>
      /// Raised when <see cref="LogoutCommand"/> runs; <see cref="VaultSurface"/> ends the session.
      /// </summary>
      public event EventHandler? LogoutRequested;

      public event EventHandler? FiltersRefreshed;

      /// <summary>
      /// Raised once the selection is settled after <see cref="SaveAsync"/>, a
      /// "Go to" (<see cref="NavigateToAsync"/>), or an undo or redo that brings a
      /// service or an account back: the host scrolls the selected service and
      /// account into view, and brings the vault forward when
      /// <see cref="SelectionRestoredEventArgs.Activate"/> is set.
      /// </summary>
      public event EventHandler<SelectionRestoredEventArgs>? SelectionRestored;

      public UserServicesViewModel(string userDisplayName)
      {
         _userDisplayName = userDisplayName;
         Title = _defaultTitle = Strings.Format(nameof(Strings.Title_UserServices), AppServices.Info.Title, _userDisplayName);

         SaveCommand = new AsyncRelayCommand(SaveAsync);
         UndoCommand = new RelayCommand(_undo, () => AppServices.Session.Database?.EditHistory.CanUndo == true);
         RedoCommand = new RelayCommand(_redo, () => AppServices.Session.Database?.EditHistory.CanRedo == true);
         UserSettingsCommand = new AsyncRelayCommand(() => _openSettingsAsync(new UserSettingsRequest()));

         if (AppServices.Session.Database is { } database)
         {
            database.EditHistory.HistoryChanged += _onEditHistoryChanged;
         }
         GeneratePasswordCommand = new AsyncRelayCommand(GeneratePasswordIntoSelectionAsync);
         ShowActivitiesCommand = new AsyncRelayCommand(() => _showAsync(new ActivitiesRequest(NeedsReview: false)));
         AppSettingsCommand = new AsyncRelayCommand(() => _openSettingsAsync(new AppSettingsRequest()));
         FocusFilterCommand = new RelayCommand(() => FocusFilterRequested?.Invoke(this, EventArgs.Empty));
         CopyIdentifierCommand = new RelayCommand(_copyIdentifier);
         CopyPasswordCommand = new RelayCommand(_copyPassword);
         ClearFiltersCommand = new RelayCommand(ClearFilters);
         LogoutCommand = new RelayCommand(() => LogoutRequested?.Invoke(this, EventArgs.Empty));
         AddServiceCommand = new RelayCommand(_addService);
         DeleteServiceCommand = new AsyncRelayCommand(_deleteServiceAsync);
         ShowActivityAlertsCommand = new AsyncRelayCommand(() => _showAsync(new ActivitiesRequest(NeedsReview: true)));
         ShowDuplicatedPasswordAlertsCommand = new AsyncRelayCommand(() => _showAsync(new DuplicatedPasswordsAlertRequest()));
         ShowExpiredPasswordAlertsCommand = new AsyncRelayCommand(() =>
            _showAsync(new AccountPasswordsAlertRequest(AlertKinds.PasswordUpdateReminder)));
         ShowLeakedPasswordAlertsCommand = new AsyncRelayCommand(() =>
            _showAsync(new AccountPasswordsAlertRequest(AlertKinds.PasswordLeaked)));
         ShowWeakPasswordAlertsCommand = new AsyncRelayCommand(() =>
            _showAsync(new AccountPasswordsAlertRequest(AlertKinds.WeakAccountPassword)));
         ShowSecuritySettingsAlertsCommand = new AsyncRelayCommand(() => _showAsync(new SecuritySettingsAlertRequest()));
         ShowPasskeyQualityAlertsCommand = new AsyncRelayCommand(() => _showAsync(new PasskeyQualityAlertRequest()));

         RefreshFilters();

         IUiTimerFactory timers = AppServices.Timers
            ?? throw new InvalidOperationException("No UI timer factory registered.");

         _titleTimer = timers.Create();
         _titleTimer.Interval = TimeSpan.FromMilliseconds(500);
         _titleTimer.Tick += _onTitleTimerElapsed;
         _titleTimer.Start();

         _filterDebounceTimer = timers.Create();
         _filterDebounceTimer.Interval = _filterDebounce;
         _filterDebounceTimer.Tick += _onFilterDebounceElapsed;

         // The instance is kept: Dispose leaves the one subscribed to.
         _navigation = AppServices.Navigation;
         _navigation.ItemRequested += _navigation_ItemRequested;
         _background = AppServices.Background;
         _background?.Leaving += _background_Leaving;
      }

      public void OnLanguageChanged()
      {
         if (_disposed)
         {
            return;
         }

         _defaultTitle = Strings.Format(nameof(Strings.Title_UserServices), AppServices.Info.Title, _userDisplayName);
         _refreshWindowTitle();
         UserId = Strings.Format(nameof(Strings.Msg_UserId), AppServices.Session.User?.ItemId);
         OnPropertyChanged(nameof(TypeLabel));

         foreach (ServiceViewModel service in _serviceViewModelsById.Values)
         {
            service.OnLanguageChanged();
         }

         LanguageRefreshed?.Invoke(this, EventArgs.Empty);
      }

      public event EventHandler? LanguageRefreshed;

      public void OnThemeChanged()
      {
         if (_disposed)
         {
            return;
         }

         foreach (ServiceViewModel service in _serviceViewModelsById.Values)
         {
            service.OnThemeChanged();
         }

         OnPropertyChanged(nameof(ShowAlertsSeverity));
         OnPropertyChanged(nameof(ShowActivityAlertsSeverity));
         OnPropertyChanged(nameof(ShowExpiredPasswordAlertsSeverity));
         OnPropertyChanged(nameof(ShowDuplicatedPasswordAlertsSeverity));
         OnPropertyChanged(nameof(ShowLeakedPasswordAlertsSeverity));
         OnPropertyChanged(nameof(ShowWeakPasswordAlertsSeverity));
         OnPropertyChanged(nameof(ShowSecuritySettingsAlertsSeverity));
         OnPropertyChanged(nameof(ShowPasskeyQualityAlertsSeverity));

         ThemeRefreshed?.Invoke(this, EventArgs.Empty);
      }

      public event EventHandler? ThemeRefreshed;

      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;

         _titleTimer.StopTimer();
         _titleTimer.Tick -= _onTitleTimerElapsed;
         _titleTimer.Dispose();

         _filterDebounceTimer.StopTimer();
         _filterDebounceTimer.Tick -= _onFilterDebounceElapsed;
         _filterDebounceTimer.Dispose();

         _navigation.ItemRequested -= _navigation_ItemRequested;
         _background?.Leaving -= _background_Leaving;
         FolderNotice?.Dispose();

         // Drop UI listeners so EndSession's Windows language/theme Apply cannot
         // refresh a closing vault view (the WPF alerts menu reorder would throw).
         if (AppServices.Session.Database is { } database)
         {
            database.EditHistory.HistoryChanged -= _onEditHistoryChanged;
         }

         _disposeServiceViewModels();

         LanguageRefreshed = null;
         ThemeRefreshed = null;
         FiltersRefreshed = null;
         SelectionRestored = null;
         FocusFilterRequested = null;
         LogoutRequested = null;

         GC.SuppressFinalize(this);
      }

      public bool IsSaving
      {
         get;
         private set => SetProperty(ref field, value);
      }

      public bool HasAlerts
      {
         get;
         private set => SetProperty(ref field, value);
      }

      /// <summary>Content of the alerts menu, rebuilt by <see cref="ApplyNotifiedAlerts"/>.</summary>
      public AlertsMenuViewModel AlertsMenu { get; } = new();

      /// <summary>What to know about the folder of the vault; <c>null</c> on hosts with paths.</summary>
      public FolderNoticeViewModel? FolderNotice { get; } = AppServices.FolderVaults is null ? null : new();

      public ICommand CommandFor(AlertGroup group) => group switch
      {
         AlertGroup.LeakedPasswords => ShowLeakedPasswordAlertsCommand,
         AlertGroup.PasskeyQuality => ShowPasskeyQualityAlertsCommand,
         AlertGroup.ExpiredPasswords => ShowExpiredPasswordAlertsCommand,
         AlertGroup.WeakPasswords => ShowWeakPasswordAlertsCommand,
         AlertGroup.ActivityReview => ShowActivityAlertsCommand,
         AlertGroup.DuplicatedPasswords => ShowDuplicatedPasswordAlertsCommand,
         _ => ShowSecuritySettingsAlertsCommand,
      };

      public void ApplyAlertSummary(AlertSummary summary)
      {
         ArgumentNullException.ThrowIfNull(summary);

         if (_disposed)
         {
            return;
         }

         ShowAlerts = Strings.Format(nameof(Strings.Msg_ShowAlerts), summary.TotalCount);
         ShowAlertsSeverity = summary.Severity;
         ShowActivityAlertsSeverity = summary[AlertGroup.ActivityReview].Severity;
         ShowExpiredPasswordAlertsSeverity = summary[AlertGroup.ExpiredPasswords].Severity;
         ShowDuplicatedPasswordAlertsSeverity = summary[AlertGroup.DuplicatedPasswords].Severity;
         ShowLeakedPasswordAlertsSeverity = summary[AlertGroup.LeakedPasswords].Severity;
         ShowWeakPasswordAlertsSeverity = summary[AlertGroup.WeakPasswords].Severity;
         ShowSecuritySettingsAlertsSeverity = summary[AlertGroup.SecuritySettings].Severity;
         ShowPasskeyQualityAlertsSeverity = summary[AlertGroup.PasskeyQuality].Severity;
         ShowActivityAlerts = Strings.Format(nameof(Strings.Msg_ShowActivityAlerts), summary[AlertGroup.ActivityReview].Count);
         ShowExpiredPasswordAlerts = Strings.Format(nameof(Strings.Msg_ShowExpiredPasswordAlerts), summary[AlertGroup.ExpiredPasswords].Count);
         ShowDuplicatedPasswordAlerts = Strings.Format(nameof(Strings.Msg_ShowDuplicatedPasswordAlerts), summary[AlertGroup.DuplicatedPasswords].Count);
         ShowLeakedPasswordAlerts = Strings.Format(nameof(Strings.Msg_ShowLeakedPasswordAlerts), summary[AlertGroup.LeakedPasswords].Count);
         ShowWeakPasswordAlerts = Strings.Format(nameof(Strings.Msg_ShowWeakPasswordAlerts), summary[AlertGroup.WeakPasswords].Count);
         ShowSecuritySettingsAlerts = Strings.Format(nameof(Strings.Msg_ShowSecuritySettingsAlerts), summary[AlertGroup.SecuritySettings].Count);
         ShowPasskeyQualityAlerts = Strings.Format(nameof(Strings.Msg_ShowPasskeyQualityAlerts), summary[AlertGroup.PasskeyQuality].Count);
         HasAlerts = summary.TotalCount != 0;
      }

      /// <summary>
      /// Applies the alerts to notify to the vault view: the Alerts button
      /// (<see cref="ApplyAlertSummary"/>, <see cref="AlertCount"/>), the services
      /// that need attention and the passkey offer (<see cref="ApplyAlerts"/>), and
      /// <see cref="AlertsMenu"/>. The texts are built in the current language, so
      /// the host applies the alerts again when they change and on
      /// <see cref="LanguageRefreshed"/>.
      /// </summary>
      public void ApplyNotifiedAlerts(IReadOnlyCollection<IAlert> alerts)
      {
         ArgumentNullException.ThrowIfNull(alerts);

         if (_disposed)
         {
            return;
         }

         AlertSummary summary = AlertSummary.From(alerts);
         ApplyAlertSummary(summary);
         ApplyAlerts(alerts);
         AlertCount = summary.TotalCount;
         AlertsMenu.Apply(summary, alerts, ServiceNamesFor, CommandFor);
      }

      /// <summary>
      /// Warns when the user has no alert notification enabled. The host calls it
      /// once the vault is shown.
      /// </summary>
      public async Task WarnIfNoAlertsToNotifyAsync()
      {
         if (_disposed
            || AppServices.Session.Database?.User is not { } user
            || user.Settings.AlertsToNotify.Count != 0
            || AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         await dialogs.WarnAsync(Strings.Msg_NoAlertsToNotify, Strings.Title_NoAlertsToNotify).ConfigureAwait(true);
      }

      /// <summary>
      /// Saves the vault, rebuilds the list, restores the service and account
      /// selection and raises <see cref="SelectionRestored"/>, also when the save
      /// fails: the user is then told why. A password edit in progress is committed
      /// first, as a click on Save does by taking the focus from the editor.
      /// </summary>
      public async Task SaveAsync()
      {
         if (IsSaving || AppServices.Session.Database is not { } database)
         {
            return;
         }

         _ = SelectedService?.SelectedAccount?.CommitPendingPassword();

         string? serviceId = SelectedService?.Service.ItemId;
         string? accountId = SelectedService?.SelectedAccount?.Account.ItemId;

         string problem;
         IsSaving = true;
         try
         {
            problem = await _trySaveAsync(database).ConfigureAwait(true);
         }
         finally
         {
            // IsSaving first: the host follows the selection again (it skips
            // that while busy), so that it shows what the restore selects.
            IsSaving = false;

            // After a failed save too: while it ran, a click could move the
            // selection without the host showing it (busy), and the copy
            // shortcuts act on the selection.
            _restoreSelection(serviceId, accountId);
         }

         if (problem.Length != 0)
         {
            await _dialogs.ErrorAsync(problem, Strings.Title_Error).ConfigureAwait(true);
         }
      }

      /// <returns>Why the vault could not be saved, to tell the user; else empty.</returns>
      private async Task<string> _trySaveAsync(IDatabase database)
      {
         try
         {
            await database.SaveAsync().ConfigureAwait(true);
         }
         catch (Exception ex) when (SaveFailureText.IsExpected(ex))
         {
            AppServices.Log.Error($"Vault save failed: {ErrorText.ForLog(ex)}");
            return SaveFailureText.Describe(database, ex);
         }

         if (FolderNotice is { } folder)
         {
            await folder.WaitForFolderAsync().ConfigureAwait(true);
         }

         return string.Empty;
      }

      private void _restoreSelection(string? serviceId, string? accountId)
      {
         if (_disposed)
         {
            return;
         }

         RefreshFilters();
         SelectedService = Services.FirstOrDefault(x => x.Service.ItemId == serviceId);

         if (SelectedService is { } service && !string.IsNullOrEmpty(accountId))
         {
            service.SelectedAccount = service.Accounts.FirstOrDefault(x => x.Account.ItemId == accountId);
         }

         SelectionRestored?.Invoke(this, new SelectionRestoredEventArgs(activate: false));
      }

      /// <summary>
      /// "Go to" from an alert or the activity log. The user's own Id, or none,
      /// opens the user settings. A service or account Id is selected, the filters
      /// cleared first, and <see cref="SelectionRestored"/> asks the host to bring
      /// the vault forward; an Id the vault does not hold is then reported.
      /// Nothing happens while the vault saves.
      /// </summary>
      internal async Task NavigateToAsync(string itemId)
      {
         if (_disposed || IsSaving || AppServices.Session.Database?.User is not { } user)
         {
            return;
         }

         if (string.IsNullOrEmpty(itemId) || itemId == user.ItemId)
         {
            await _openSettingsAsync(new UserSettingsRequest()).ConfigureAwait(true);
            return;
         }

         bool found = TrySelectItem(itemId);

         SelectionRestored?.Invoke(this, new SelectionRestoredEventArgs(activate: true));

         if (!found && AppServices.Dialogs is { } dialogs)
         {
            await dialogs.WarnAsync(Strings.Format(nameof(Strings.Msg_ItemNotFound), itemId), Strings.Title_ItemNotFound).ConfigureAwait(true);
         }
      }

      /// <summary>
      /// Clears the filters and selects the service or account with <paramref name="itemId"/>.
      /// </summary>
      public bool TrySelectItem(string itemId)
      {
         if (string.IsNullOrEmpty(itemId))
         {
            return false;
         }

         ClearFilters();
         _filterDebounceTimer.StopTimer();
         RefreshFilters();

         switch (itemId[0])
         {
            case 'S':
               SelectedService = Services.FirstOrDefault(x => x.Service.ItemId == itemId);
               break;
            case 'A':
               SelectedService = Services.FirstOrDefault(x => x.Service.Accounts.Any(y => y.ItemId == itemId));
               if (SelectedService is { } service)
               {
                  service.SelectedAccount = service.Accounts.FirstOrDefault(x => x.Account.ItemId == itemId);
               }
               break;
            default:
               SelectedService = null;
               break;
         }

         return SelectedService is not null;
      }

      /// <summary>
      /// Opens the generator, also when no account is selected (it copies the
      /// password it shows on opening), and writes the inserted password into the
      /// account that was selected when it opened, if any, unless the vault closed,
      /// is saving or no longer holds that account by then. Nothing happens while
      /// the vault saves.
      /// </summary>
      public async Task GeneratePasswordIntoSelectionAsync()
      {
         if (IsSaving || AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         AccountViewModel? account = SelectedService?.SelectedAccount;
         string? password = await dialogs.ShowAsync(new GeneratePasswordRequest()).ConfigureAwait(true);

         // The generator need not be modal (other hosts): the vault can have
         // closed, started a save or lost that account meanwhile.
         if (!string.IsNullOrEmpty(password)
            && !_disposed
            && !IsSaving
            && account is not null
            && _isInVault(account.Account))
         {
            account.Password = password;
         }
      }

      public ServiceViewModel AddService()
      {
         ServiceViewModel? serviceViewModel = Services.FirstOrDefault(x =>
            Strings.IsPlaceholderName(x.ServiceName, nameof(Strings.Msg_NewServicePrefix)));

         if (serviceViewModel is null && AppServices.Session.User is { } user)
         {
            IService service = user.AddService(Strings.Msg_NewServicePrefix + DateTime.Now.Ticks);
            serviceViewModel = new ServiceViewModel(service);
            _serviceViewModelsById[service.ItemId] = serviceViewModel;
            Services.Insert(0, serviceViewModel);
         }

         return serviceViewModel!;
      }

      public int DeleteService(ServiceViewModel serviceViewModel)
      {
         int index = Services.IndexOf(serviceViewModel);

         _ = Services.Remove(serviceViewModel);
         _ = _serviceViewModelsById.Remove(serviceViewModel.Service.ItemId);
         AppServices.Session.User?.DeleteService(serviceViewModel.Service);
         serviceViewModel.Dispose();

         return index < Services.Count ? index : Services.Count - 1;
      }

      public void ClearFilters()
      {
         ServiceFilter = TextFilter = IdentifierFilter = string.Empty;
         Type = IdentifierViewModel.AllIdentifierType;
         ChangedItemsOnly = false;
         AttentionOnly = false;
      }

      public void RefreshFilters()
      {
         if (AppServices.Session.User is not { } user)
         {
            Services.Clear();
            _disposeServiceViewModels();
            SelectedService = null;
            FiltersRefreshed?.Invoke(this, EventArgs.Empty);
            return;
         }

         _ensureServiceViewModels(user);

         // The service kept while it was being fixed goes once another is chosen.
         if (_keptServiceId != SelectedService?.Service.ItemId)
         {
            _keptServiceId = null;
         }

         ServiceViewModel[] visible = [.. _serviceViewModelsById.Values
            .Where(x => x.Service.MeetsFilterConditions(ServiceFilter, IdentifierFilter, TextFilter, ChangedItemsOnly, Type))
            // Under the "needs attention" filter, a service without an alert is
            // shown only while it is being fixed (see ApplyAlerts), never just
            // because it is selected.
            .Where(x => !AttentionOnly || x.NeedsAttention || x.Service.ItemId == _keptServiceId)
            .OrderBy(x => x.Service.ServiceName, LocalizationService.TextComparer)];

         foreach (ServiceViewModel serviceViewModel in visible)
         {
            serviceViewModel.ApplyFilters(IdentifierFilter, TextFilter, ChangedItemsOnly, Type);
         }

         string? selectedId = SelectedService?.Service.ItemId;

         Services.Clear();

         foreach (ServiceViewModel serviceViewModel in visible)
         {
            Services.Add(serviceViewModel);
         }

         SelectedService = selectedId is not null
            ? Services.FirstOrDefault(x => x.Service.ItemId == selectedId) ?? Services.FirstOrDefault()
            : Services.FirstOrDefault();

         FiltersRefreshed?.Invoke(this, EventArgs.Empty);
      }

      private async Task _openSettingsAsync<TRequest>(TRequest request)
         where TRequest : IViewRequest<bool>
      {
         await _showAsync(request).ConfigureAwait(true);
         // Re-assert the vault's culture/theme after the modal: nested dialogs can
         // briefly apply the login screen's (Windows') language or theme alone.
         AppServices.Session.ApplySessionLanguage();
         AppServices.Session.ApplySessionAppearance();
         RefreshFilters();
      }

      private void _raiseHistoryCommands()
      {
         ((RelayCommand)UndoCommand).RaiseCanExecuteChanged();
         ((RelayCommand)RedoCommand).RaiseCanExecuteChanged();
      }

      private static IDialogService _dialogs
         => AppServices.Dialogs ?? throw new InvalidOperationException("No dialog service registered.");

      private static async Task _showAsync(IViewRequest<bool> request)
         => _ = await _dialogs.ShowAsync(request).ConfigureAwait(true);

      private void _undo()
         => _replay(static history => history.Undo());

      private void _redo()
         => _replay(static history => history.Redo());

      private void _replay(Action<IEditHistory> replay)
      {
         HashSet<string> known = [.. _itemIds()];
         if (AppServices.Session.Database is { } database)
         {
            replay(database.EditHistory);
         }

         _reloadAfterHistory(_itemIds().FirstOrDefault(id => !known.Contains(id)));
      }

      // A service comes before its accounts.
      private static IEnumerable<string> _itemIds()
         => AppServices.Session.User?.Services
            .SelectMany(service => service.Accounts.Select(account => account.ItemId).Prepend(service.ItemId)) ?? [];

      private void _reloadAfterHistory(string? broughtBackId)
      {
         // Undo / redo can restore the user's alert mask as well.
         AppServices.Session.Alerts.RefreshSavedMask();

         string? selectedServiceId = SelectedService?.Service.ItemId;
         string? selectedAccountId = SelectedService?.SelectedAccount?.Account.ItemId;

         // Force AccountView to rebuild identifier rows / password box from the model.
         foreach (ServiceViewModel service in _serviceViewModelsById.Values)
         {
            service.SyncFromModel();
         }

         RefreshFilters();

         if (selectedServiceId is not null)
         {
            SelectedService = Services.FirstOrDefault(x => x.Service.ItemId == selectedServiceId)
               ?? SelectedService;
         }

         if (SelectedService is not null
            && selectedAccountId is not null)
         {
            SelectedService.SelectedAccount = SelectedService.Accounts
               .FirstOrDefault(x => x.Account.ItemId == selectedAccountId)
               ?? SelectedService.SelectedAccount;
         }

         // The service or account that comes back is selected, unless a filter hides it.
         if (broughtBackId is not null
            && Services.FirstOrDefault(x => x.Service.ItemId == broughtBackId
               || x.Accounts.Any(y => y.Account.ItemId == broughtBackId)) is { } broughtBack)
         {
            SelectedService = broughtBack;
            broughtBack.SelectedAccount = broughtBack.Accounts.FirstOrDefault(x => x.Account.ItemId == broughtBackId)
               ?? broughtBack.SelectedAccount;
            SelectionRestored?.Invoke(this, new SelectionRestoredEventArgs(activate: false));
         }

         AppServices.Session.Database?.RefreshAlerts();
         _raiseHistoryCommands();
      }

      // HistoryChanged can come from the session timer thread (auto-logout clears
      // the history while closing): command re-queries must run on the UI thread.
      private void _onEditHistoryChanged(object? sender, EventArgs e)
         => UiThread.Post(_raiseHistoryCommands);

      private void _addService()
         => SelectedService = AddService();

      // The very instance: Undo and Redo can rebuild an account under its ItemId.
      private static bool _isInVault(IAccount account)
         => AppServices.Session.Database?.User?.Services
            .Any(service => service.Accounts.Any(x => ReferenceEquals(x, account))) == true;

      // Ctrl+Shift+L: the selected account's Copy. Not while saving: a click can
      // move the selection then without the host showing it (busy), until
      // SaveAsync restores it.
      private void _copyIdentifier()
      {
         if (!IsSaving)
         {
            SelectedService?.SelectedAccount?.CopyIdentifierCommand.Execute(null);
         }
      }

      // Ctrl+Shift+P: the selected account's Copy. Not while saving: the commit
      // would make the UI thread wait for Core to write the vault (and see
      // _copyIdentifier).
      private void _copyPassword()
      {
         if (!IsSaving)
         {
            SelectedService?.SelectedAccount?.CopyPasswordCommand.Execute(null);
         }
      }

      // The system may kill the hidden app: a password being typed is stored first. Even
      // while the vault saves, at the price of a wait: nothing is on screen any more.
      private void _background_Leaving(object? sender, EventArgs e)
         => SelectedService?.SelectedAccount?.CommitPendingPassword();

      // "Go to" in an alert or the activity log, on the UI thread. Awaited, so
      // that a failure surfaces through the host's unhandled-exception handler.
      private async void _navigation_ItemRequested(object? sender, ItemNavigationEventArgs e)
         => await NavigateToAsync(e.ItemId).ConfigureAwait(true);

      private async Task _deleteServiceAsync()
      {
         if (SelectedService is not { } serviceViewModel
            || await _dialogs.ConfirmAsync(
               Strings.Format(nameof(Strings.Msg_DeleteService), serviceViewModel.ServiceDisplay),
               Strings.Title_DeleteService).ConfigureAwait(true) != DialogResult.Yes)
         {
            return;
         }

         int index = DeleteService(serviceViewModel);
         SelectedService = index >= 0 && index < Services.Count ? Services[index] : null;
      }

      private void _ensureServiceViewModels(IUser user)
      {
         // The first service holding an ItemId owns its view model.
         Dictionary<string, IService> live = new(StringComparer.Ordinal);
         foreach (IService service in user.Services)
         {
            _ = live.TryAdd(service.ItemId, service);
         }

         foreach ((string id, ServiceViewModel serviceViewModel) in _serviceViewModelsById.ToList())
         {
            // A service rebuilt under the same ItemId (undo, autosave replay)
            // gets a new view model: the old one would edit an instance that is
            // no longer in the vault.
            if (!live.TryGetValue(id, out IService? service)
               || !ReferenceEquals(serviceViewModel.Service, service))
            {
               _ = _serviceViewModelsById.Remove(id);
               serviceViewModel.Dispose();
            }
         }

         foreach ((string id, IService service) in live)
         {
            if (!_serviceViewModelsById.ContainsKey(id))
            {
               _serviceViewModelsById[id] = new ServiceViewModel(service);
            }
         }
      }

      private void _disposeServiceViewModels()
      {
         foreach (ServiceViewModel serviceViewModel in _serviceViewModelsById.Values)
         {
            serviceViewModel.Dispose();
         }

         _serviceViewModelsById.Clear();
      }

      private void _scheduleRefresh()
      {
         // Coalesce rapid keystrokes into a single RefreshFilters call so the
         // ServiceViewModel tree is not rebuilt on every character.
         _filterDebounceTimer.StopTimer();
         _filterDebounceTimer.Start();
      }

      private void _onFilterDebounceElapsed(object? sender, EventArgs e)
      {
         _filterDebounceTimer.StopTimer();
         RefreshFilters();
      }

      private void _onTitleTimerElapsed(object? sender, EventArgs e)
         => _refreshWindowTitle();

      private void _refreshWindowTitle()
      {
         // Rebuild the base in the app's culture every tick so a language change
         // that missed OnLanguageChanged cannot leave a stale-language title for
         // up to one timer interval (500 ms).
         _defaultTitle = Strings.Format(
            nameof(Strings.Title_UserServices),
            AppServices.Info.Title,
            _userDisplayName);

         string title = _defaultTitle;

         if (AppServices.Session.Database?.User is { } user)
         {
            if (user.HasChanged())
            {
               title += " - *";
            }

            int sessionLeftTime = AppServices.Session.Database.SessionLeftTime ?? 0;

            // LogoutTimeout 0 keeps SessionLeftTime at 0 forever. Reading
            // Settings.LogoutTimeout here would go through Touch and reset the
            // idle countdown every title tick, so we key off the left-time value.
            title += sessionLeftTime == 0
               ? Strings.Msg_SessionUnlimitedTime
               : Strings.Format(nameof(Strings.Msg_SessionLeftTime), sessionLeftTime / 60, sessionLeftTime % 60);

            IsSessionUnlimited = sessionLeftTime == 0;
            SessionText = sessionLeftTime == 0
               ? Strings.Msg_SessionNoLimit
               : Strings.Format(nameof(Strings.Msg_SessionLeft), sessionLeftTime / 60, sessionLeftTime % 60);

            // Counted from the service view models already held: reading
            // user.Services here would go through Touch and reset the idle and
            // clipboard countdowns on every tick. HasChanged() itself does not touch.
            int changedServices = _serviceViewModelsById.Values.Count(static x => x.HasUnsavedChanges);
            ChangeCount = changedServices != 0 ? changedServices : user.HasChanged() ? 1 : 0;
         }

         Title = title;
      }
   }
}
