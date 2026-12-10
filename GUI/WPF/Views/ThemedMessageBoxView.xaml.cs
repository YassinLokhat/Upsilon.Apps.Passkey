using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Localization;

namespace Upsilon.Apps.Passkey.GUI.WPF.Views
{
   /// <summary>
   /// Themed replacement for <see cref="MessageBox"/> that follows application
   /// light/dark resources instead of the native Win32 dialog chrome.
   /// Title and body are caller-supplied snapshots; button labels refresh via
   /// <see cref="ILanguageAware"/> if the UI culture changes while open.
   /// </summary>
   internal sealed partial class ThemedMessageBoxView : Window, ILanguageAware
   {
      private MessageBoxButton _buttons = MessageBoxButton.OK;
      private bool _cancelRequested;
      private bool _answered;

      public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;

      private ThemedMessageBoxView()
      {
         InitializeComponent();
         Loaded += (_, _) => this.PostLoadSetup();
         ContentRendered += (_, _) =>
         {
            if (_cancelRequested)
            {
               _closeWith(MessageBoxResult.Cancel);
            }
         };
      }

      /// <summary>Shows the message modally and returns the button the user chose.</summary>
      /// <param name="cancellationToken">
      /// Closes the message with <see cref="MessageBoxResult.Cancel"/> when
      /// cancelled, from any thread (for example when the session ends).
      /// </param>
      public static MessageBoxResult Show(
         Window? owner,
         string text,
         string title,
         MessageBoxButton buttons = MessageBoxButton.OK,
         MessageBoxImage image = MessageBoxImage.None,
         CancellationToken cancellationToken = default)
      {
         ThemedMessageBoxView dialog = new()
         {
            Owner = owner,
            Title = title,
            _buttons = buttons,
         };

         if (owner is null)
         {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
         }

         dialog._messageText.Text = text.Trim();
         dialog._configureIcon(image);
         dialog._configureButtons(buttons);

         using CancellationTokenRegistration cancellation = cancellationToken.Register(
            () => _ = dialog.Dispatcher.BeginInvoke(dialog._cancel));

         _ = dialog.ShowDialog();
         return dialog.Result;
      }

      public void OnLanguageChanged()
         => _configureButtons(_buttons);

      private void _configureIcon(MessageBoxImage image)
      {
         if (image == MessageBoxImage.None)
         {
            _iconText.Visibility = Visibility.Collapsed;
            return;
         }

         (_iconText.Text, Brush brush) = image switch
         {
            MessageBoxImage.Information => ("i", _brush("InfoBrush")),
            MessageBoxImage.Warning => ("!", _brush("WarningBrush")),
            MessageBoxImage.Error => ("✕", _brush("DangerBrush")),
            MessageBoxImage.Question => ("?", _brush("AccentBrush")),
            _ => (string.Empty, _brush("ForegroundBrush")),
         };

         if (string.IsNullOrEmpty(_iconText.Text))
         {
            _iconText.Visibility = Visibility.Collapsed;
            return;
         }

         _iconText.Foreground = brush;
         _iconText.Visibility = Visibility.Visible;
      }

      private void _configureButtons(MessageBoxButton buttons)
      {
         _buttonsPanel.Children.Clear();

         switch (buttons)
         {
            case MessageBoxButton.OK:
               _addButton(Strings.Button_OK, MessageBoxResult.OK, isDefault: true, isCancel: true);
               break;

            case MessageBoxButton.OKCancel:
               _addButton(Strings.Button_OK, MessageBoxResult.OK, isDefault: true);
               _addButton(Strings.Button_Cancel, MessageBoxResult.Cancel, isCancel: true);
               break;

            case MessageBoxButton.YesNo:
               _addButton(Strings.Button_Yes, MessageBoxResult.Yes, isDefault: true);
               _addButton(Strings.Button_No, MessageBoxResult.No, isCancel: true);
               break;

            case MessageBoxButton.YesNoCancel:
               _addButton(Strings.Button_Yes, MessageBoxResult.Yes, isDefault: true);
               _addButton(Strings.Button_No, MessageBoxResult.No);
               _addButton(Strings.Button_Cancel, MessageBoxResult.Cancel, isCancel: true);
               break;
         }
      }

      private void _addButton(
         string label,
         MessageBoxResult result,
         bool isDefault = false,
         bool isCancel = false)
      {
         Button button = new()
         {
            Content = label,
            MinWidth = 75,
            IsDefault = isDefault,
            IsCancel = isCancel,
         };

         button.Click += (_, _) => _closeWith(result);
         _ = _buttonsPanel.Children.Add(button);
      }

      private void _closeWith(MessageBoxResult result)
      {
         // A cancellation can land right after a click: the first answer wins,
         // and DialogResult cannot be set again on a closing window.
         if (_answered)
         {
            return;
         }

         _answered = true;
         Result = result;
         DialogResult = true;
      }

      /// <summary>
      /// Runs on the dialog's thread. DialogResult can only be set while the
      /// dialog is shown: a cancellation that arrives earlier is applied once
      /// the content is rendered.
      /// </summary>
      private void _cancel()
      {
         if (_cancelRequested)
         {
            return;
         }

         _cancelRequested = true;

         if (IsVisible)
         {
            _closeWith(MessageBoxResult.Cancel);
         }
      }

      private static Brush _brush(string key)
         => Application.Current?.TryFindResource(key) as Brush
            ?? Brushes.White;
   }
}
