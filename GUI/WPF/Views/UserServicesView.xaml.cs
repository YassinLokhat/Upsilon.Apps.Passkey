using static Upsilon.Apps.Passkey.GUI.Presentation.Helper.IItemHelper;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using Upsilon.Apps.Passkey.GUI.WPF.Utils;
using Upsilon.Apps.Passkey.GUI.WPF.ViewModels;

using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

using AppServices = Upsilon.Apps.Passkey.GUI.WPF.Services.AppServices;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Interaction logic for UserServicesView.xaml
   /// </summary>
   internal sealed partial class UserServicesView : Window, IDisposable, ILanguageAware
   {
      private readonly UserServicesViewModel _viewModel;
      private readonly HeldKeySelection _servicesHeldKeys;
      private readonly IDatabase _database;
      private bool _isClosing;
      private bool _forceClose;
      private bool _exitPromptActive;
      /// <summary>
      /// Set when <see cref="NotifiedAlertsChanged"/> arrives before
      /// <see cref="FrameworkElement.IsLoaded"/> so Loaded can apply the broker.
      /// </summary>
      private bool _alertsMenuDirty;

      private static ISessionService _session => AppServices.Session;
      private static IWindowDialogService _dialogs => AppServices.Dialogs;
      private static INavigationService _navigation => AppServices.Navigation;

      private UserServicesView()
      {
         InitializeComponent();

         _database = _session.Database
            ?? throw new InvalidOperationException("UserServicesView requires an active session.");

         _navigation.ItemRequested += _navigation_ItemRequested;

         DataContext = _viewModel = new($"{_session.User}");
         _servicesHeldKeys = new HeldKeySelection(_services_LB, _showSelectedService);
         _viewModel.FiltersRefreshed += _viewModel_FiltersRefreshed;
         _viewModel.LanguageRefreshed += (_, _) => _refreshAlertsMenuFromSession();
         _viewModel.ThemeRefreshed += (_, _) => _refreshAlertsMenuFromSession();
         _viewModel.SaveRequested += (_, _) => _save();
         _viewModel.GeneratePasswordRequested += (_, _) => _generateRandomPassword();
         _viewModel.FocusFilterRequested += (_, _) => _focusServiceFilter();
         _viewModel.CopyIdentifierRequested += (_, _) => _copyIdentifierOrPassword(Key.L);
         _viewModel.CopyPasswordRequested += (_, _) => _copyIdentifierOrPassword(Key.P);
         _viewModel.LogoutRequested += (_, _) => _logout();

         if (_viewModel.SelectedService is not null)
         {
            _service_SV.SetDataContext(_viewModel.SelectedService);
         }

         _alerts_MI.Visibility = Visibility.Collapsed;

         _ = _serviceFilter_TB.Focus();

         _database.DatabaseClosed += _database_DatabaseClosed;
         _session.Alerts.NotifiedAlertsChanged += _alerts_NotifiedAlertsChanged;
         Loaded += _userServicesView_Loaded;
         Closing += _window_Closing;
         SourceInitialized += (_, _) =>
         {
            if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source)
            {
               source.AddHook(_liveResizeHook);
            }
         };
      }

      private const int WM_ENTERSIZEMOVE = 0x0231;
      private const int WM_EXITSIZEMOVE = 0x0232;

      // True while the user drags a window edge (or moves the window).
      private bool _liveResize;

      private IntPtr _liveResizeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
      {
         if (msg == WM_ENTERSIZEMOVE)
         {
            BeginLiveResize();
         }
         else if (msg == WM_EXITSIZEMOVE)
         {
            EndLiveResize();
         }

         return IntPtr.Zero;
      }

      /// <summary>
      /// While a window edge is dragged, the side columns keep their width and only
      /// the password core stretches: re-measuring every list row on each step is
      /// what made resizing struggle. The columns take their proportional width once
      /// the edge is released (<see cref="EndLiveResize"/>).
      /// </summary>
      internal void BeginLiveResize() => _liveResize = true;

      internal void EndLiveResize()
      {
         if (!_liveResize)
         {
            return;
         }

         _liveResize = false;
         _applyLayoutTokens(new Size(ActualWidth, ActualHeight));
      }

      private void _alerts_NotifiedAlertsChanged(object? sender, EventArgs e)
      {
         // May fire before Loaded (login scan often finishes first). Defer via
         // the dispatcher; if still not loaded, mark dirty so Loaded applies.
         _ = Dispatcher.BeginInvoke(() =>
         {
            if (_isClosing)
            {
               return;
            }

            if (!IsLoaded)
            {
               _alertsMenuDirty = true;
               return;
            }

            _refreshAlertsMenuFromSession();
         });
      }

      private void _viewModel_FiltersRefreshed(object? sender, EventArgs e)
      {
         _viewModel.ApplyAlerts(_notifiedAlerts());
         // Selection is owned by the VM; keep the service detail pane in sync.
         _service_SV.SetDataContext(_viewModel.SelectedService);
         if (_viewModel.SelectedService is not null)
         {
            _services_LB.ScrollIntoView(_viewModel.SelectedService);
         }
      }

      private void _database_DatabaseClosed(object? sender, Interfaces.Events.LogoutEventArgs e)
      {
         // While the exit prompt is pending, its continuation ends the window
         // once the prompt is gone: Closing refuses a DialogResult meanwhile.
         if (Volatile.Read(ref _exitPromptActive))
         {
            return;
         }

         this.DatabaseClosed(_isClosing);
      }

      public void OnLanguageChanged()
         => this.ForwardToDataContext();

      public static bool ShowUser()
      {
         using UserServicesView view = new();

         // Only an explicit DialogResult (Logout menu or session-timeout via
         // WindowHelper) should keep the login window open. Closing with X /
         // Alt+F4 leaves DialogResult null — that must exit the app, not
         // return to MainWindow.
         return AppServices.Dialogs.ShowDialog(view) == true;
      }

      private void _userServicesView_Loaded(object sender, RoutedEventArgs e)
      {
         this.PostLoadSetup();

         // Early NotifiedAlertsChanged only sets the dirty flag; always apply
         // the broker here so the menu is not stuck empty until Save.
         if (_alertsMenuDirty)
         {
            _alertsMenuDirty = false;
         }

         _refreshAlertsMenuFromSession();
         _ = _viewModel.WarnIfNoAlertsToNotifyAsync();
      }

      private void _copyIdentifierOrPassword(Key key)
      {
         string? toInsert = null;

         switch (key)
         {
            case Key.L:
               toInsert = _service_SV.GetSelectedIdentifier();
               break;
            case Key.P:
               toInsert = _service_SV.GetSelectedPassword();
               break;
         }

         if (!string.IsNullOrEmpty(toInsert))
         {
            AppServices.Clipboard.SetText(toInsert, ClipboardManager.AutoClearAfter);
         }
      }

      private void _generateRandomPassword()
      {
         if (this.GetIsBusy())
         {
            return;
         }

         string? password = PasswordGenerator.ShowGeneratePasswordDialog();

         if (password is null)
         {
            return;
         }

         _service_SV.SetSelectedPassword(password);
      }

      private void _logout()
      {
         if (_isClosing || this.GetIsBusy())
         {
            return;
         }

         DialogResult = true;
      }

      private void _window_Closing(object? sender, CancelEventArgs e)
      {
         if (_forceClose)
         {
            return;
         }

         if (_exitPromptActive)
         {
            e.Cancel = true;
            return;
         }

         // Logout / session-timeout: return to MainWindow; leave any refresh running.
         if (DialogResult == true)
         {
            return;
         }

         if (!AppServices.OfflineLeakFilterUpdate.IsBusy)
         {
            return;
         }

         // App exit path — prompt while the filter job is busy. The prompt is
         // shown once Closing has returned: a modal opened here, or a Close()
         // called here, leaves the window in its closing state, where the
         // DialogResult set by an auto-logout is ignored and the vault stays
         // on screen without a session.
         e.Cancel = true;
         Volatile.Write(ref _exitPromptActive, true);
         _ = Dispatcher.BeginInvoke(_promptExitAsync);
      }

      private async void _promptExitAsync()
      {
         OfflineLeakFilterUpdateService update = AppServices.OfflineLeakFilterUpdate;
         VaultExitDecision decision = VaultExitDecision.Stay;

         try
         {
            decision = await VaultExitPrompt.ConfirmExitAsync(_database, AppServices.AsyncDialogs, () => update.IsBusy).ConfigureAwait(true);
         }
         finally
         {
            Volatile.Write(ref _exitPromptActive, false);
         }

         if (_isClosing || !IsLoaded)
         {
            return;
         }

         // DatabaseClosed is raised after the user is cleared and skipped while
         // the prompt was pending: checking the user once the flag is down
         // leaves no gap for a session that ended meanwhile.
         if (_database.User is null)
         {
            decision = VaultExitDecision.SessionEnded;
         }

         switch (decision)
         {
            case VaultExitDecision.SessionEnded:
               DialogResult = true;
               break;

            case VaultExitDecision.ExitContinueUpdate:
               update.ContinueThroughExit = true;
               update.SkipClosePrompt = true;
               _exit();
               break;

            case VaultExitDecision.ExitCancelUpdate:
               update.Cancel();
               update.SkipClosePrompt = true;
               _exit();
               break;

            case VaultExitDecision.Exit:
               _exit();
               break;

            default:
               break;
         }
      }

      private void _exit()
      {
         _forceClose = true;
         Close();
      }

      private void _window_Closed(object sender, EventArgs e)
      {
         _isClosing = true;

         _database.DatabaseClosed -= _database_DatabaseClosed;
         _session.Alerts.NotifiedAlertsChanged -= _alerts_NotifiedAlertsChanged;

         _navigation.ItemRequested -= _navigation_ItemRequested;

         _dialogs.Close<AccountPasswordsAlertView>();
         _dialogs.Close<DuplicatedPasswordsAlertView>();
         _dialogs.Close<SecuritySettingsAlertView>();
         _dialogs.Close<PasskeyQualityAlertView>();
         _dialogs.Close<UserActivitiesView>();

         // Drop any PasswordBox / history plaintext before tearing down the session.
         _service_SV.SetDataContext(null);

         // Dispose the VM before EndSession: Apply(Windows language/theme) would
         // otherwise raise LanguageRefreshed/ThemeRefreshed and try to reorder
         // the alerts MenuItems on an already-unloaded window.
         _viewModel.Dispose();

         _session.EndSession();
      }

      private void _services_LB_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
      {
         if (this.GetIsBusy())
         {
            return;
         }

         _session.User?.Shake();

         // A held arrow key: the list follows every step, the service is shown
         // for the row the keys stop on.
         if (_servicesHeldKeys.Defer())
         {
            return;
         }

         // The list's own selection (what was just clicked), not the view model's
         // copy, which a binding may not have caught up with yet.
         _service_SV.SetDataContext(_services_LB.SelectedItem as ServiceViewModel, ContentTransition.Direction(_services_LB, e));
      }

      private bool _showSelectedService()
      {
         if (_isClosing)
         {
            return true;
         }

         if (this.GetIsBusy())
         {
            return false;
         }

         ServiceViewModel? selected = _services_LB.SelectedItem as ServiceViewModel;
         if (ReferenceEquals(_service_SV.DataContext, selected))
         {
            return true;
         }

         int from = _services_LB.Items.IndexOf(_service_SV.DataContext);
         int to = _services_LB.Items.IndexOf(selected);
         _service_SV.SetDataContext(selected, from < 0 || to < 0 ? 0 : Math.Sign(to - from));
         return true;
      }

      private async void _save()
      {
         // The busy cursor is set synchronously before the first await, so it
         // doubles as the re-entrancy guard against a second save being started
         // while this one is still running.
         if (this.GetIsBusy())
         {
            return;
         }

         string? serviceId = _service_SV.GetServiceId();
         string? accountId = _service_SV.GetAccountId();

         this.SetIsBusy(true);

         try
         {
            IDatabase? database = _session.Database;

            if (database is not null)
            {
               await database.SaveAsync().ConfigureAwait(true);
            }
         }
         finally
         {
            this.SetIsBusy(false);
         }

         if (_isClosing)
         {
            return;
         }

         _viewModel.RefreshFilters();
         _viewModel.SelectedService = _viewModel.Services.FirstOrDefault(x => x.Service.ItemId == serviceId);

         if (!string.IsNullOrEmpty(accountId))
         {
            _ = _service_SV.SelectAccount(accountId);
         }
      }

      private void _refreshAlertsMenuFromSession()
      {
         if (_isClosing)
         {
            return;
         }

         if (!IsLoaded)
         {
            _alertsMenuDirty = true;
            return;
         }

         _alertsMenuDirty = false;
         _updateAlertsMenu(_notifiedAlerts());
      }

      private static IAlert[] _notifiedAlerts()
         => [.. _session.Alerts.GetNotifiedAlerts()];

      private void _updateAlertsMenu(IAlert[] alerts)
      {
         if (_isClosing || !IsLoaded)
         {
            return;
         }

         _viewModel.ApplyNotifiedAlerts(alerts);
         _alerts_MI.Visibility = _viewModel.HasAlerts ? Visibility.Visible : Visibility.Collapsed;
         _rebuildAlertsMenu(_viewModel.AlertsMenu);
      }

      /// <summary>
      /// Rebuilds the alerts dropdown from <paramref name="menu"/>: a title row
      /// ("20 alerts" + legend), then each area header and its rows. Rows without
      /// alerts stay at the end, collapsed. The rows are the named items of the
      /// XAML, which keep their bindings; their Tag holds the subtitle.
      /// </summary>
      private void _rebuildAlertsMenu(AlertsMenuViewModel menu)
      {
         _alerts_MI.Items.Clear();

         _ = _alerts_MI.Items.Add(new MenuItem
         {
            Style = (Style)FindResource("AlertMenuTitle"),
            Header = menu.Title,
         });

         foreach (AlertsMenuSection section in menu.Sections)
         {
            _ = _alerts_MI.Items.Add(new MenuItem
            {
               Style = (Style)FindResource("AlertGroupHeader"),
               Header = section.Header,
            });

            foreach (AlertsMenuEntry entry in section.Entries)
            {
               _ = _alerts_MI.Items.Add(_prepareAlertRow(entry, Visibility.Visible));
            }
         }

         foreach (AlertsMenuEntry entry in menu.HiddenEntries)
         {
            _ = _alerts_MI.Items.Add(_prepareAlertRow(entry, Visibility.Collapsed));
         }
      }

      /// <summary>The named row of the entry's group, with its subtitle and visibility set.</summary>
      private MenuItem _prepareAlertRow(AlertsMenuEntry entry, Visibility visibility)
      {
         MenuItem item = _menuItemFor(entry.Group);
         item.Tag = entry.Subtitle;
         item.Visibility = visibility;
         return item;
      }

      /// <summary>
      /// Layout tokens follow the window, as computed by <see cref="VaultLayoutPolicy"/>:
      /// columns grow with the width (with min / max), padding between layers
      /// tightens on short or narrow windows, and the shortcut chips drop on narrow ones.
      /// </summary>
      private void _window_SizeChanged(object sender, SizeChangedEventArgs e) => _applyLayoutTokens(e.NewSize);

      private void _applyLayoutTokens(Size size)
      {
         VaultLayoutMetrics layout = VaultLayoutPolicy.Compute(size.Width, size.Height);
         bool compact = layout.Compact;

         // The widths change on every resize step: bound directly, they update only
         // their own columns, and not at all while an edge is being dragged.
         if (!_liveResize)
         {
            VaultLayout.Current.Set(layout.ServicesWidth, layout.AccountsWidth, layout.AccountColumnWidth);
         }

         // Window resources make WPF walk the whole window to find their users, so
         // these are written only when they change (at the compact threshold).
         _setToken("BodyMargin", compact ? new Thickness(8, 12, 8, 8) : new Thickness(16, 20, 16, 12));
         _setToken("LayerHeaderPadding", compact ? new Thickness(10, 14, 10, 6) : new Thickness(14, 20, 14, 12));
         _setToken("LayerInset", compact ? new Thickness(8, 14, 8, 8) : new Thickness(14, 22, 14, 14));
         _setToken("ColumnPadding", compact ? new Thickness(8, 8, 8, 8) : new Thickness(10, 12, 10, 12));
         _setToken("CorePadding", compact ? new Thickness(14, 16, 14, 8) : new Thickness(20, 24, 20, 16));
         _setToken("CoreGap", compact ? new Thickness(0, 8, 0, 0) : new Thickness(0, 18, 0, 0));
         _setToken("CoreCaptionGap", compact ? new Thickness(0, 8, 0, 4) : new Thickness(0, 18, 0, 6));
         _setToken("CoreButtonHeight", compact ? 34d : 38d);
         _setToken("RightChipVisibility", layout.ShowRightChips ? Visibility.Visible : Visibility.Collapsed);
         _setToken("CoreChipVisibility", layout.ShowCoreChips ? Visibility.Visible : Visibility.Collapsed);
      }

      private void _setToken(string key, object value)
      {
         if (!Equals(Resources[key], value))
         {
            Resources[key] = value;
         }
      }

      private MenuItem _menuItemFor(AlertGroup group) => group switch
      {
         AlertGroup.LeakedPasswords => _leakedPasswordAlerts_MI,
         AlertGroup.PasskeyQuality => _passkeyQualityAlerts_MI,
         AlertGroup.ExpiredPasswords => _expiredPasswordAlerts_MI,
         AlertGroup.WeakPasswords => _weakPasswordAlerts_MI,
         AlertGroup.ActivityReview => _activityAlerts_MI,
         AlertGroup.DuplicatedPasswords => _duplicatedPasswordAlerts_MI,
         _ => _securitySettingsAlerts_MI,
      };

      private void _clearFilter()
      {
         if (this.GetIsBusy())
         {
            return;
         }

         _viewModel.ClearFilters();
      }

      private void _focusServiceFilter()
      {
         _serviceFilter_TB.SelectAll();
         _ = _serviceFilter_TB.Focus();
      }

      private void _openUserSettings()
      {
         if (this.GetIsBusy())
         {
            return;
         }

         UserSettingsView.ShowUserSettings();
         _viewModel.RefreshFilters();
      }

      private void _navigation_ItemRequested(object? sender, ItemNavigationEventArgs e)
      {
         string itemId = e.ItemId;
         if (_session.Database?.User is null)
         {
            return;
         }

         if (string.IsNullOrEmpty(itemId)
            || _session.Database.User.ItemId == itemId)
         {
            _openUserSettings();
            return;
         }

         _ = Activate();

         _clearFilter();

         switch (itemId[0])
         {
            case 'S':
               _viewModel.SelectedService = _viewModel.Services.FirstOrDefault(x => x.Service.ItemId == itemId);
               break;
            case 'A':
               _viewModel.SelectedService = _viewModel.Services.FirstOrDefault(x => x.Service.Accounts.Any(y => y.ItemId == itemId));
               if (!_service_SV.SelectAccount(itemId))
               {
                  _viewModel.SelectedService = null;
               }
               break;
            default:
               break;
         }

         if (_viewModel.SelectedService is not null)
         {
            _services_LB.ScrollIntoView(_viewModel.SelectedService);
         }
         else
         {
            _dialogs.Warn(Strings.Format(nameof(Strings.Msg_ItemNotFound), itemId), Strings.Title_ItemNotFound);
         }
      }

      public void Dispose()
      {
         _dispose(true);
         GC.SuppressFinalize(this);
      }

      private void _dispose(bool disposing)
      {
         if (disposing)
         {
            _viewModel.Dispose();
         }
      }

      /// <summary>
      /// The vault layer's info button shows the user Id as a tooltip and copies
      /// it on click (it used to be the frame header, copied on right-click).
      /// </summary>
      private void _copyUserId_Click(object sender, RoutedEventArgs e)
      {
         string? itemId = AppServices.Session.User?.ItemId;

         if (itemId is null)
         {
            return;
         }

         AppServices.Clipboard.SetText(itemId);

         e.Handled = true;
      }
   }
}
