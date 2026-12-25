using static Upsilon.Apps.Passkey.GUI.Presentation.Helper.IItemHelper;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;

using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

using AppServices = Upsilon.Apps.Passkey.GUI.WPF.Services.AppServices;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Interaction logic for UserServicesView.xaml. When it closes, and what its
   /// close tears down, is up to the shared <see cref="VaultSurface"/>.
   /// </summary>
   internal sealed partial class UserServicesView : Window, ILanguageAware
   {
      private readonly VaultSurface _vault;
      private readonly UserServicesViewModel _viewModel;
      private readonly HeldKeySelection _servicesHeldKeys;
      private bool _isClosing;
      /// <summary>
      /// Set when <see cref="NotifiedAlertsChanged"/> arrives before
      /// <see cref="FrameworkElement.IsLoaded"/> so Loaded can apply the broker.
      /// </summary>
      private bool _alertsMenuDirty;

      private static ISessionService _session => AppServices.Session;

      internal UserServicesView(VaultSurface vault)
      {
         ArgumentNullException.ThrowIfNull(vault);

         // First: closing a window that failed to load reads them.
         _vault = vault;
         _viewModel = vault.ViewModel;

         InitializeComponent();

         DataContext = _viewModel;
         _servicesHeldKeys = new HeldKeySelection(_services_LB, _showSelectedService);
         _viewModel.FiltersRefreshed += _viewModel_FiltersRefreshed;
         _viewModel.LanguageRefreshed += (_, _) => _refreshAlertsMenuFromSession();
         _viewModel.ThemeRefreshed += (_, _) => _refreshAlertsMenuFromSession();
         _viewModel.FocusFilterRequested += (_, _) => _focusServiceFilter();
         _viewModel.SelectionRestored += _viewModel_SelectionRestored;
         _viewModel.PropertyChanged += _viewModel_PropertyChanged;

         if (_viewModel.SelectedService is not null)
         {
            _service_SV.SetDataContext(_viewModel.SelectedService);
         }

         _alerts_MI.Visibility = Visibility.Collapsed;

         _ = _serviceFilter_TB.Focus();

         _vault.CloseRequested += _vault_CloseRequested;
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
         if (_isClosing)
         {
            return;
         }

         _viewModel.ApplyAlerts(_notifiedAlerts());
         // Selection is owned by the VM; keep the service detail pane in sync.
         _service_SV.SetDataContext(_viewModel.SelectedService);
         if (_viewModel.SelectedService is not null)
         {
            _services_LB.ScrollIntoView(_viewModel.SelectedService);
         }
      }

      /// <summary>
      /// After a save, a "Go to", or an undo or redo that brings an item back: the
      /// selected service and account scroll into view, and a "Go to" brings the
      /// vault forward.
      /// </summary>
      private void _viewModel_SelectionRestored(object? sender, SelectionRestoredEventArgs e)
      {
         if (_isClosing)
         {
            return;
         }

         if (e.Activate)
         {
            _ = Activate();
         }

         if (_viewModel.SelectedService is { } service)
         {
            _services_LB.ScrollIntoView(service);
            _service_SV.ScrollToSelectedAccount();
         }
      }

      // A save shows the wait cursor, which the busy guards of the view read.
      private void _viewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
      {
         if (e.PropertyName == nameof(UserServicesViewModel.IsSaving))
         {
            this.SetIsBusy(_viewModel.IsSaving);
         }
      }

      private void _vault_CloseRequested(object? sender, EventArgs e) => this.CloseModal(_isClosing);

      public void OnLanguageChanged()
         => this.ForwardToDataContext();

      private void _userServicesView_Loaded(object sender, RoutedEventArgs e)
      {
         this.PostLoadSetup();

         // The session ended before the window was up: DialogResult is refused until now.
         if (_vault.IsCloseRequested)
         {
            _vault_CloseRequested(this, EventArgs.Empty);
            return;
         }

         // Early NotifiedAlertsChanged only sets the dirty flag; always apply
         // the broker here so the menu is not stuck empty until Save.
         if (_alertsMenuDirty)
         {
            _alertsMenuDirty = false;
         }

         _refreshAlertsMenuFromSession();
         _ = _viewModel.WarnIfNoAlertsToNotifyAsync();
      }

      private void _window_Closing(object? sender, CancelEventArgs e)
      {
         if (_vault.OnClosing())
         {
            // The user's own close did not go through CloseRequested, which does this.
            this.CloseOwnedWindows();
            return;
         }

         // The exit prompt is shown once Closing has returned: a modal opened
         // here, or a Close() called here, leaves the window in its closing
         // state, where the DialogResult set by an auto-logout is ignored and
         // the vault stays on screen without a session.
         e.Cancel = true;
         _ = Dispatcher.BeginInvoke(_requestCloseAsync);
      }

      private async void _requestCloseAsync() => await _vault.RequestCloseAsync().ConfigureAwait(true);

      private void _window_Closed(object sender, EventArgs e)
      {
         _isClosing = true;

         _vault.CloseRequested -= _vault_CloseRequested;
         _session.Alerts.NotifiedAlertsChanged -= _alerts_NotifiedAlertsChanged;

         try
         {
            // Drop any PasswordBox / history plaintext before tearing down the session.
            // No pane yet when the window failed to load.
            _service_SV?.SetDataContext(null);
         }
         finally
         {
            _vault.OnClosed();
         }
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

      private void _focusServiceFilter()
      {
         _serviceFilter_TB.SelectAll();
         _ = _serviceFilter_TB.Focus();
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
