using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Views;
using SharedServices = Upsilon.Apps.Passkey.GUI.Presentation.Services.AppServices;
using IDialogService = Upsilon.Apps.Passkey.GUI.Presentation.Services.IDialogService;
namespace Upsilon.Apps.Passkey.GUI.WPF.Services
{
   /// <summary>
   /// WPF dialogs are modal, so the async <see cref="IDialogService"/> members
   /// complete synchronously once the window closes.
   /// </summary>
   internal sealed class DialogService : IWindowDialogService, IDialogService
   {
      private readonly Dictionary<Type, Window> _singletons = [];

      /// <summary>
      /// A cancelled token closes the prompt with <see cref="DialogResult.Cancel"/>:
      /// the caller's state is gone (for example the session ended), so no
      /// answer may be applied to it.
      /// </summary>
      public Task<DialogResult> ConfirmAsync(string text, string title, DialogButtons buttons = DialogButtons.YesNo, DialogIcon icon = DialogIcon.Question, CancellationToken cancellationToken = default)
      {
         if (cancellationToken.IsCancellationRequested)
         {
            return Task.FromResult(DialogResult.Cancel);
         }

         Window? owner = _resolveOwner();
         _keepFocus();
         return Task.FromResult(ToDialogResult(ThemedMessageBoxView.Show(owner, text, title, ToButton(buttons), ToImage(icon), cancellationToken)));
      }

      public Task InfoAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         Info(text, title);
         return Task.CompletedTask;
      }

      public Task WarnAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         Warn(text, title);
         return Task.CompletedTask;
      }

      public Task ErrorAsync(string text, string title, CancellationToken cancellationToken = default)
      {
         Error(text, title);
         return Task.CompletedTask;
      }

      public Task<string?> PickBrowseFolderAsync(string title, string defaultPath, CancellationToken cancellationToken = default)
         => Task.FromResult(PickBrowseFolder(title, defaultPath));

      public Task<string?> PickOpenFileAsync(string filter, string title, CancellationToken cancellationToken = default)
         => Task.FromResult(PickOpenFile(filter, title));

      public Task<string?> PickSaveFileAsync(string filter, string title, string? defaultFileName = null, string? initialDirectory = null, CancellationToken cancellationToken = default)
         => Task.FromResult(PickSaveFile(filter, title, defaultFileName, initialDirectory));

      /// <summary>
      /// A token already cancelled gives <c>default</c> without showing anything.
      /// A modal window does not observe a later cancellation: no caller passes
      /// a token yet.
      /// </summary>
      public Task<TResult?> ShowAsync<TResult>(IViewRequest<TResult> request, CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(request);

         if (cancellationToken.IsCancellationRequested)
         {
            return Task.FromResult<TResult?>(default);
         }

         object? result = request switch
         {
            GeneratePasswordRequest => PasswordGenerator.ShowGeneratePasswordDialog(),
            InsertIdentifierRequest r => InsertIdentifierView.InsertIdentifierDialog(r.Identifiers, r.Current),
            ShowQrCodeRequest r => _done(() => QrCodeView.ShowQrCode(r.Content, r.DelayMilliseconds)),
            ConfirmCredentialsRequest r => CredentialsConfirmationView.ShowConfirmationDialog(r.Credentials, r.IsNew),
            ActivitiesRequest r => _done(() => ShowSingleton(
               () => new UserActivitiesView(r.NeedsReview),
               view => view.ViewModel.Apply(r))),
            AccountPasswordsAlertRequest r => _done(() => ShowSingleton(
               () => new AccountPasswordsAlertView(r.Kind),
               view => view.ViewModel.Apply(r))),
            DuplicatedPasswordsAlertRequest => _done(() => ShowSingleton(() => new DuplicatedPasswordsAlertView())),
            PasskeyQualityAlertRequest => _done(() => ShowSingleton(() => new PasskeyQualityAlertView())),
            SecuritySettingsAlertRequest => _done(() => ShowSingleton(() => new SecuritySettingsAlertView())),
            UserSettingsRequest => _done(UserSettingsView.ShowUserSettings),
            AppSettingsRequest => _done(AppSettingsView.ShowAppSettings),
            _ => _unhandled(request),
         };

         return Task.FromResult(result is TResult typed ? typed : default);
      }

      private static bool _done(Action show)
      {
         show();
         return true;
      }

      private static object? _unhandled(object request)
      {
         SharedServices.Log.Warn($"No WPF view registered for {request.GetType().Name}.");
         return null;
      }

      internal static MessageBoxButton ToButton(DialogButtons buttons) => buttons switch
      {
         DialogButtons.OK => MessageBoxButton.OK,
         DialogButtons.OKCancel => MessageBoxButton.OKCancel,
         DialogButtons.YesNoCancel => MessageBoxButton.YesNoCancel,
         _ => MessageBoxButton.YesNo,
      };

      internal static MessageBoxImage ToImage(DialogIcon icon) => icon switch
      {
         DialogIcon.Information => MessageBoxImage.Information,
         DialogIcon.Warning => MessageBoxImage.Warning,
         DialogIcon.Error => MessageBoxImage.Error,
         DialogIcon.Question => MessageBoxImage.Question,
         _ => MessageBoxImage.None,
      };

      internal static DialogResult ToDialogResult(MessageBoxResult result) => result switch
      {
         MessageBoxResult.OK => DialogResult.OK,
         MessageBoxResult.Cancel => DialogResult.Cancel,
         MessageBoxResult.Yes => DialogResult.Yes,
         MessageBoxResult.No => DialogResult.No,
         _ => DialogResult.None,
      };

      public bool? ShowDialog<TWindow>(TWindow window) where TWindow : Window
      {
         ArgumentNullException.ThrowIfNull(window);

         window.Owner = _resolveOwner();
         _keepFocus();
         return window.ShowDialog();
      }

      public TWindow ShowSingleton<TWindow>(Func<TWindow> factory, Action<TWindow>? configure = null) where TWindow : Window
      {
         ArgumentNullException.ThrowIfNull(factory);

         if (_singletons.TryGetValue(typeof(TWindow), out Window? existing)
            && existing is TWindow loaded
            && loaded.IsLoaded)
         {
            configure?.Invoke(loaded);
            _ = loaded.Activate();
            return loaded;
         }

         TWindow window = factory();

         configure?.Invoke(window);

         window.Closed += (_, _) =>
         {
            if (_singletons.TryGetValue(typeof(TWindow), out Window? tracked) && ReferenceEquals(tracked, window))
            {
               _ = _singletons.Remove(typeof(TWindow));
            }
         };

         _singletons[typeof(TWindow)] = window;
         window.Show();

         return window;
      }

      public TWindow? GetSingleton<TWindow>() where TWindow : Window
      {
         return _singletons.TryGetValue(typeof(TWindow), out Window? window) ? window as TWindow : null;
      }

      public void Close<TWindow>() where TWindow : Window
      {
         if (_singletons.TryGetValue(typeof(TWindow), out Window? window))
         {
            _ = _singletons.Remove(typeof(TWindow));
            window.CloseWithOwnedWindows();
         }
      }

      public MessageBoxResult Confirm(string text, string title, MessageBoxButton button = MessageBoxButton.YesNo, MessageBoxImage image = MessageBoxImage.Question)
      {
         Window? owner = _resolveOwner();
         _keepFocus();
         return ThemedMessageBoxView.Show(owner, text, title, button, image);
      }

      public void Info(string text, string title)
         => _ = Confirm(text, title, MessageBoxButton.OK, MessageBoxImage.Information);

      public void Warn(string text, string title)
         => _ = Confirm(text, title, MessageBoxButton.OK, MessageBoxImage.Warning);

      public void Error(string text, string title)
         => _ = Confirm(text, title, MessageBoxButton.OK, MessageBoxImage.Error);

      public string? PickBrowseFolder(string title, string defaultPath)
      {
         OpenFolderDialog dialog = new()
         {
            Title = title,
            InitialDirectory = defaultPath,
         };

         _keepFocus();
         return (dialog.ShowDialog() ?? false) ? dialog.FolderName : null;
      }

      public string? PickOpenFile(string filter, string title)
      {
         OpenFileDialog dialog = new()
         {
            Title = title,
            Filter = filter,
         };

         _keepFocus();
         return (dialog.ShowDialog() ?? false) ? dialog.FileName : null;
      }

      public string? PickSaveFile(string filter, string title, string? defaultFileName = null, string? initialDirectory = null)
      {
         SaveFileDialog dialog = new()
         {
            Title = title,
            Filter = filter,
            FileName = defaultFileName ?? string.Empty,
         };

         if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
         {
            dialog.InitialDirectory = initialDirectory;
         }

         _keepFocus();
         return (dialog.ShowDialog() ?? false) ? dialog.FileName : null;
      }

      /// <summary>
      /// Before a modal dialog: the button that opens it is disabled while its
      /// command runs, so it could not take the keyboard focus back, and the
      /// window would hear no shortcut until the next click. The window takes the
      /// focus instead. The button must not get it back either: an Enter still
      /// held down after the answer would press it again.
      /// </summary>
      private static void _keepFocus()
      {
         if (Keyboard.FocusedElement is UIElement { IsEnabled: false } button)
         {
            _ = Window.GetWindow(button)?.Focus();
         }
      }

      private static Window? _resolveOwner()
      {
         Application? app = Application.Current;
         if (app is null)
         {
            return null;
         }

         Window? active = null;
         Window? topVisible = null;

         foreach (Window window in app.Windows)
         {
            if (!window.IsLoaded || !window.IsVisible)
            {
               continue;
            }

            if (window.IsActive)
            {
               active = window;
               break;
            }

            // Prefer the most recently opened visible window over a hidden
            // MainWindow (kept hidden under the vault window).
            topVisible = window;
         }

         return active ?? topVisible ?? app.MainWindow;
      }
   }
}
