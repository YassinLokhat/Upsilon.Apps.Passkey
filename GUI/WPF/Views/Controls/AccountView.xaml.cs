using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Controls;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using Upsilon.Apps.Passkey.GUI.WPF.Themes;
namespace Upsilon.Apps.Passkey.GUI.WPF.Views.Controls
{
   /// <summary>
   /// Interaction logic for AccountView.xaml
   /// </summary>
   internal sealed partial class AccountView : UserControl
   {
      private AccountViewModel? _viewModel;

      // The clipboard strip's state (shown / countdown text / clear) lives in its
      // view model; this view only animates it.
      private readonly ClipboardStatusViewModel _clipboardStatus = new();

      private string? _getAccountId() => _viewModel?.Account.ItemId;

      public AccountView()
      {
         InitializeComponent();

         // History rows are reused (a new account, scrolling): a row's masked
         // password is set for its own entry each time it gets one, and wiped the
         // moment it lets go, so a reused row never holds another entry's password.
         // (A new row has no template yet here; its Loaded handler fills it.)
         _passwords_LB.ContainerPrepared += (row, item) =>
         {
            if (item is PasswordViewModel entry && PooledListBox.Find<VisiblePasswordBox>(row) is VisiblePasswordBox passwordBox)
            {
               passwordBox.Password = entry.Password;
            }
         };
         _passwords_LB.ContainerCleared += row => PooledListBox.Find<VisiblePasswordBox>(row)?.Clear();

         _clipboard_G.DataContext = _clipboardStatus;
         _clipboardStatus.CountdownStarted += _clipboardStatus_CountdownStarted;
         _clipboardStatus.PropertyChanged += _clipboardStatus_PropertyChanged;
         Loaded += (_, _) => _clipboardStatus.Start();
         Unloaded += (_, _) => _clipboardStatus.Stop();
      }

      /// <summary>New copy: slide the strip in and restart the progress line.</summary>
      private void _clipboardStatus_CountdownStarted(object? sender, EventArgs e)
      {
         _clipboard_G.Visibility = Visibility.Visible;
         _ = Motion.Enter(_clipboard_G);
         _ = Motion.Progress(_clipboardProgress_R, _clipboardStatus.Remaining);
      }

      /// <summary>Cleared: fade the strip out.</summary>
      private void _clipboardStatus_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
      {
         if (e.PropertyName == nameof(ClipboardStatusViewModel.IsActive)
            && !_clipboardStatus.IsActive
            && _clipboard_G.Visibility == Visibility.Visible)
         {
            _ = Motion.FadeOutThenCollapse(_clipboard_G);
         }
      }

      /// <summary>
      /// Identifier row "⋯": selects that row, then opens its menu (move up, move
      /// down, delete) bound to this account's identifier commands.
      /// </summary>
      private void _identifierMore_Click(object sender, RoutedEventArgs e)
      {
         if (_viewModel is null || sender is not Button button)
         {
            return;
         }

         // Built on first use (see IdentifierMoreMenu), then kept with the row.
         button.ContextMenu ??= (ContextMenu)FindResource("IdentifierMoreMenu");
         ContextMenu menu = button.ContextMenu;

         if (button.DataContext is IdentifierViewModel identifier)
         {
            _identifiers_LB.SelectedItem = identifier;
         }

         menu.DataContext = _viewModel;
         menu.PlacementTarget = button;
         menu.Placement = PlacementMode.Bottom;
         menu.IsOpen = true;
      }

      /// <summary>
      /// The account layer's info button shows the account Id as a tooltip and
      /// copies it on click (it used to be the frame header, copied on right-click).
      /// </summary>
      private void _copyAccountId_Click(object sender, RoutedEventArgs e)
      {
         string? itemId = _getAccountId();

         if (itemId is null)
         {
            return;
         }

         AppServices.Clipboard.SetText(itemId);

         e.Handled = true;
      }

      internal void SetDataContext(AccountViewModel? dataContext)
      {
         // The editor belongs to the account shown: let go of it, and of the view
         // model, before the box is wiped, so that no commit reads an emptied box
         // or writes this account's password back into it.
         AccountViewModel? previous = _viewModel;
         previous?.AttachPasswordInput(null);

         // The password box colour is set from code (the box is not bound): follow
         // the view model when it changes, e.g. after a theme switch.
         previous?.PropertyChanged -= _viewModel_PropertyChanged;
         _viewModel = null;

         // Drop any previously revealed / mirrored secrets before switching.
         _clearSecrets();

         dataContext?.PropertyChanged += _viewModel_PropertyChanged;

         if (dataContext is null)
         {
            DataContext = null;
            _identifiers_LB.ItemsSource = null;

            return;
         }

         // Identifiers.Count == 0 forces a rebuild (e.g. after Undo/Redo SyncFromModel).
         bool sameAccount = ReferenceEquals(previous, dataContext) && dataContext.Identifiers.Count > 0;
         DataContext = _viewModel = dataContext;

         // Keep existing IdentifierViewModels (and their per-row baselines) when
         // re-selecting the same account after switching away.
         if (!sameAccount)
         {
            _viewModel.LoadIdentifiers();
         }

         _identifiers_LB.ItemsSource = _viewModel.Identifiers;
         if (_identifiers_LB.SelectedIndex < 0 && _viewModel.Identifiers.Count > 0)
         {
            _identifiers_LB.SelectedIndex = 0;
         }

         _password_VPB.Password = _viewModel.Password;
         _password_VPB.BackgroundColor = VisualStateBrushes.For(_viewModel.PasswordState);
         _refreshPasswordHistory();

         // Copy, QR, Save and the window's shortcuts commit what the box holds first.
         _viewModel.AttachPasswordInput(_password_VPB);
      }

      private void _viewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
      {
         if (!ReferenceEquals(sender, _viewModel) || _viewModel is null)
         {
            return;
         }

         switch (e.PropertyName)
         {
            case nameof(AccountViewModel.PasswordState):
               _password_VPB.BackgroundColor = VisualStateBrushes.For(_viewModel.PasswordState);
               break;

            // Committed from the box or written by the generator: the box shows
            // the stored password (unchanged when it already does) and the
            // history gets the new entry.
            case nameof(AccountViewModel.Password):
               _password_VPB.Password = _viewModel.Password;
               _refreshPasswordHistory();
               break;

            default:
               break;
         }
      }

      private void _clearSecrets()
      {
         _password_VPB.Clear();

         if (_passwords_LB.ItemsSource is IEnumerable<PasswordViewModel> history)
         {
            foreach (PasswordViewModel entry in history)
            {
               entry.Clear();
            }
         }

         _passwords_LB.ItemsSource = null;
      }

      private void _refreshPasswordHistory()
      {
         if (_passwords_LB.ItemsSource is IEnumerable<PasswordViewModel> previous)
         {
            foreach (PasswordViewModel entry in previous)
            {
               entry.Clear();
            }
         }

         // The rows fill their masked password on Loaded, which runs in the same
         // pass as the layout, before that frame is drawn. No extra layout pass here:
         // one for the whole switch is enough.
         _passwords_LB.ItemsSource = _viewModel?.Passwords;
      }

      private void _value_TextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
      {
         NumericTextBoxHelper.PreviewTextInput(sender, e);
      }

      private void _value_TextBox_Pasting(object sender, DataObjectPastingEventArgs e)
      {
         NumericTextBoxHelper.Pasting(sender, e);
      }

      private void _value_TextBox_TextChanged(object sender, TextChangedEventArgs e)
      {
         NumericTextBoxHelper.TextChanged(sender, e);
      }

      private void _password_VPB_Validated(object sender, EventArgs e)
      {
         if (this.GetIsBusy()
            || _viewModel is null)
         {
            return;
         }

         // A change comes back through PropertyChanged (box, history, colour).
         _ = _viewModel.CommitPassword(_password_VPB);
      }

      private void _password_VPB_Aborted(object sender, EventArgs e)
      {
         if (this.GetIsBusy()
            || _viewModel is null)
         {
            return;
         }

         // Escape cancels the in-progress edit: restore the committed password
         // and its dirty/leak background instead of leaving an empty buffer.
         _password_VPB.Password = _viewModel.Password;
         _password_VPB.BackgroundColor = VisualStateBrushes.For(_viewModel.PasswordState);
      }

      private void _passwords_VPB_Loaded(object sender, RoutedEventArgs e)
      {
         if (sender is not VisiblePasswordBox passwordBox)
         {
            return;
         }

         try
         {
            passwordBox.Password = ((PasswordViewModel)((ContentPresenter)passwordBox.TemplatedParent).Content).Password;
         }
         catch (InvalidCastException)
         {
            System.Diagnostics.Trace.TraceWarning("Loading password view failed");
         }
      }

      private void _copyPassword_Clicked(object sender, RoutedEventArgs e)
      {
         if (this.GetIsBusy()
            || _viewModel is null)
         {
            return;
         }

         // Commits what the box holds first (the access key does not take the focus).
         _viewModel.CopyPasswordCommand.Execute(null);

         // One brighter pulse of the core's glow, then it settles.
         _ = Motion.Pulse(_corePulse_B);
      }

      private void _showQrCodePassword_Clicked(object sender, RoutedEventArgs e)
      {
         if (this.GetIsBusy()
            || _viewModel is null)
         {
            return;
         }

         _viewModel.ShowQrCodePasswordCommand.Execute(null);
      }

      private void _identifiers_LB_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
      {
         // Focusing a TextBox/ComboBox inside a row does not always select that ListBoxItem;
         // sync so Copy / QR / Ctrl+Shift+L / move / delete use the focused identifier.
         if (_identifiers_LB.ContainerFromElement(e.NewFocus as DependencyObject) is ListBoxItem item)
         {
            item.IsSelected = true;
         }
      }

      private async void _identifier_TextBox_KeyUp(object sender, KeyEventArgs e)
      {
         if (this.GetIsBusy()
            || e.Key is not Key.Enter
            || sender is not FrameworkElement element
            || element.DataContext is not IdentifierViewModel viewModel)
         {
            return;
         }

         // Awaited: a failure surfaces on the dispatcher, as in the other views.
         await AccountViewModel.EditIdentifierAsync(viewModel).ConfigureAwait(true);
      }
   }
}
