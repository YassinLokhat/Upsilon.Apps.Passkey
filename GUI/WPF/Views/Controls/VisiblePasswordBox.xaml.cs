using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Controls;
using Upsilon.Apps.Passkey.GUI.WPF.Adapters;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views.Controls
{
   /// <summary>
   /// Interaction logic for VisiblePasswordBox.xaml. As an <see cref="ISecretInput"/>,
   /// it lets a ViewModel read what is typed only when it commits it.
   /// </summary>
   internal sealed partial class VisiblePasswordBox : UserControl, ISecretInput
   {
      private readonly PasswordBoxSecretInput _input;
      private readonly SecretField _secret;

      /// <summary>
      /// Reads from / writes to the underlying <see cref="PasswordBox"/>. The
      /// reveal TextBox only holds a plaintext copy while the password is revealed.
      /// </summary>
      public string Password
      {
         get => _passwordBox.Password;
         set
         {
            if (_passwordBox.Password != value)
            {
               _passwordBox.Password = value;
            }

            _secret.RefreshMirror();
         }
      }

      /// <summary>True while the password is shown in clear.</summary>
      public bool IsRevealed => _secret.IsRevealed;

      public bool ReadOnly
      {
         get => !_secret.IsEnabled;
         set
         {
            _secret.IsEnabled = !value;

            // A read-only field sits in a row of plain actions (history: Copy, QR):
            // its reveal button is a plain icon like them, not a framed square
            // attached to an edit box.
            if (value)
            {
               _view_B.Style = (Style)FindResource("SmallIconButton");
               _view_B.ClearValue(WidthProperty);
               _view_B.ClearValue(HeightProperty);
               _view_B.Margin = new Thickness(4, 0, 0, 0);
               _view_B.VerticalAlignment = VerticalAlignment.Center;
            }
            else
            {
               // Back to the framed square attached to the edit box (as in XAML).
               _view_B.Style = (Style)FindResource("IconButton");
               _view_B.Height = double.NaN;
               _view_B.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(ActualHeight)) { ElementName = "_root" });
               _view_B.Margin = new Thickness(-1, 0, 0, 0);
               _view_B.ClearValue(VerticalAlignmentProperty);
            }
         }
      }

      /// <summary>
      /// Forwards to <see cref="Control.Background"/> so code-behind and XAML
      /// bindings both paint the inner PasswordBox / reveal TextBox.
      /// </summary>
      public Brush BackgroundColor
      {
         get => Background;
         set => Background = value;
      }

      public event EventHandler? PasswordChanged;
      public event EventHandler? Validated;
      public event EventHandler? Aborted;

      public VisiblePasswordBox()
      {
         InitializeComponent();
         _input = new PasswordBoxSecretInput(_passwordBox);
         _secret = new SecretField(_input, mirrorsPlaintext: true);

         // Keep DataContext on the inner tree only: the UserControl must inherit
         // the parent DataContext so attributes like Background="{Binding …}" resolve.
         _root.DataContext = _secret;

         _passwordBox.LostFocus += _passwordBox_LostFocus;
         _passwordBox.KeyUp += _passwordBox_KeyUp;
         _passwordBox.PasswordChanged += _passwordBox_PasswordChanged;
      }

      public new void Focus()
      {
         _ = _passwordBox.Focus();
      }

      /// <summary>
      /// The password for one immediate use, read through the PasswordBox's
      /// SecureString (see <see cref="PasswordBoxSecretInput"/>).
      /// </summary>
      public string Read() => _input.Read();

      /// <summary>Same as setting <see cref="Password"/>.</summary>
      public void Write(string secret) => Password = secret;

      /// <summary>
      /// Clears both the PasswordBox buffer and any revealed plaintext copy.
      /// </summary>
      public void Clear() => _secret.Clear();

      private void _passwordBox_LostFocus(object sender, RoutedEventArgs e)
      {
         Validated?.Invoke(this, EventArgs.Empty);
      }

      private void _passwordBox_PasswordChanged(object sender, RoutedEventArgs e)
      {
         _secret.RefreshMirror();
         PasswordChanged?.Invoke(this, EventArgs.Empty);
      }

      private void _passwordBox_KeyUp(object sender, KeyEventArgs e)
      {
         switch (e.Key)
         {
            case Key.Enter:
               Validated?.Invoke(this, EventArgs.Empty);
               break;
            case Key.Escape:
               if (ReadOnly)
               {
                  break;
               }

               // Clear the edit buffer, then let the host restore the committed value.
               Clear();
               Aborted?.Invoke(this, EventArgs.Empty);
               break;
         }
      }

      // Left button only: the button captures it, so the release always comes back here.
      private void _viewButton_MouseDown(object sender, MouseButtonEventArgs e)
      {
         if (e.ChangedButton == MouseButton.Left)
         {
            _secret.Reveal();
         }
      }

      private void _viewButton_MouseUp(object sender, MouseButtonEventArgs e) => _secret.Mask();

      // Alt+Tab or a modal steals the capture before the release arrives.
      private void _viewButton_LostMouseCapture(object sender, MouseEventArgs e) => _secret.Mask();

      private void _root_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
      {
         if (!(bool)e.NewValue)
         {
            _secret.Mask();
         }
      }
   }
}
