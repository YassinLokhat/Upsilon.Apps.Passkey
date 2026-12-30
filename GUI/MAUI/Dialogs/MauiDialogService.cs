using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   /// <summary>
   /// The dialogs of the MAUI host. They do not block the UI thread: each one completes when its view
   /// closes, at once when no window can show it. UI thread only.
   /// </summary>
   internal sealed class MauiDialogService(ViewRegistry views) : IDialogService
   {
      /// <summary>Where the dialogs are shown. Set again with each window: Android may create another one.</summary>
      public DialogHost? Host { get; set; }

      public async Task<DialogResult> ConfirmAsync(string text, string title, DialogButtons buttons = DialogButtons.YesNo, DialogIcon icon = DialogIcon.Question, CancellationToken cancellationToken = default)
      {
         using SessionScope scope = SessionScope.Capture();
         DialogResult answer = await _tellAsync(text, title, buttons, icon, scope, cancellationToken).ConfigureAwait(true);

         // Given up before any answer, with the vault it was about for one: nobody agreed to anything.
         return answer == DialogResult.None ? DialogResult.Cancel : answer;
      }

      public Task InfoAsync(string text, string title, CancellationToken cancellationToken = default)
         => _tellAsync(text, title, DialogIcon.Information, cancellationToken);

      public Task WarnAsync(string text, string title, CancellationToken cancellationToken = default)
         => _tellAsync(text, title, DialogIcon.Warning, cancellationToken);

      public Task ErrorAsync(string text, string title, CancellationToken cancellationToken = default)
         => _tellAsync(text, title, DialogIcon.Error, cancellationToken);

      // The pickers come with the platform adapters. Until then, it is as if the user gave up.
      public Task<string?> PickBrowseFolderAsync(string title, string defaultPath, CancellationToken cancellationToken = default)
         => Task.FromResult<string?>(null);

      public Task<string?> PickOpenFileAsync(string filter, string title, CancellationToken cancellationToken = default)
         => Task.FromResult<string?>(null);

      public Task<string?> PickSaveFileAsync(string filter, string title, string? defaultFileName = null, string? initialDirectory = null, CancellationToken cancellationToken = default)
         => Task.FromResult<string?>(null);

      public async Task<TResult?> ShowAsync<TResult>(IViewRequest<TResult> request, CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(request);

         if (cancellationToken.IsCancellationRequested)
         {
            return default;
         }

         if (views.Find(request) is not { } open)
         {
            AppServices.Log.Warn($"No MAUI view registered for {request.GetType().Name}.");
            return default;
         }

         // Before the ViewModel is created: a vault that closes meanwhile takes the dialog with it.
         using SessionScope scope = SessionScope.Capture();
         return await open(request).ConfigureAwait(true) is { } dialog
            ? await _runAsync(dialog, scope, cancellationToken).ConfigureAwait(true)
            : default;
      }

      private async Task _tellAsync(string text, string title, DialogIcon icon, CancellationToken cancellationToken)
      {
         using SessionScope scope = SessionScope.CaptureForMessage();
         _ = await _tellAsync(text, title, DialogButtons.OK, icon, scope, cancellationToken).ConfigureAwait(true);
      }

      private Task<DialogResult> _tellAsync(string text, string title, DialogButtons buttons, DialogIcon icon, SessionScope scope, CancellationToken cancellationToken)
      {
         MessageBoxViewModel viewModel = new(text, title, buttons, icon);
         return _runAsync(new Dialog<DialogResult>(viewModel, new MessageBoxContent(viewModel)), scope, cancellationToken);
      }

      private async Task<TResult?> _runAsync<TResult>(Dialog<TResult> dialog, SessionScope scope, CancellationToken cancellationToken)
      {
         if (Host is not { } host)
         {
            dialog.ViewModel.OnClosed();
            return default;
         }

         return await DialogRunner.RunAsync(dialog.ViewModel, host.CreateView(dialog.Content), scope, cancellationToken).ConfigureAwait(true);
      }
   }
}
