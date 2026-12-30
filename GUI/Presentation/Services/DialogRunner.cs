using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Shows a dialog on a host whose views do not block the UI thread. The first of these ends it,
   /// and the others are ignored: its ViewModel is done, the user leaves it, what it belongs to
   /// ends, or the request is cancelled. However it ends, the view closes, then the ViewModel lets go
   /// of what it holds. UI thread only.
   /// </summary>
   internal static class DialogRunner
   {
      /// <summary>
      /// Shows <paramref name="viewModel"/> in <paramref name="view"/> until it ends. The caller goes
      /// on in a turn of its own, never inside the work of whoever ended the dialog.
      /// </summary>
      /// <param name="viewModel">What is shown. Released in all cases, even when nothing was shown.</param>
      /// <param name="view">Where it is shown. It may still be there when it does not close as asked.</param>
      /// <param name="scope">
      /// What the dialog belongs to, taken before <paramref name="viewModel"/> was created: a vault that
      /// closed in between is then known. The thread that ends it never waits for the UI thread.
      /// </param>
      /// <param name="cancellationToken">Gives the dialog up, from any thread.</param>
      /// <returns>
      /// The result of <paramref name="viewModel"/>; <c>default</c> once <paramref name="scope"/> ended or
      /// the request was cancelled, even after an answer.
      /// </returns>
      /// <exception cref="InvalidOperationException">
      /// No <see cref="AppServices.Ui"/>: a vault would close the view from its own thread.
      /// </exception>
      public static async Task<TResult?> RunAsync<TResult>(
         IDialogViewModel<TResult> viewModel,
         IDialogHostView view,
         SessionScope scope,
         CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(viewModel);
         ArgumentNullException.ThrowIfNull(view);
         ArgumentNullException.ThrowIfNull(scope);

         bool isGivenUp() => scope.HasEnded || cancellationToken.IsCancellationRequested;
         Showing<TResult> showing = new(viewModel, view);
         try
         {
            if (AppServices.Ui is null)
            {
               throw new InvalidOperationException("No UI dispatcher registered.");
            }

            using CancellationTokenRegistration ended = scope.Token.Register(showing.PostEnd);
            using CancellationTokenRegistration cancelled = cancellationToken.Register(showing.PostEnd);
            if (!isGivenUp())
            {
               showing.Start();
               await showing.Over.ConfigureAwait(true);
            }
         }
         finally
         {
            showing.Release();
         }

         // Read here, and not where the dialog ended: its vault may have closed since.
         return isGivenUp() ? default : viewModel.Result;
      }

      private sealed class Showing<TResult>(IDialogViewModel<TResult> viewModel, IDialogHostView view)
      {
         private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
         private bool _isShown;
         private bool _isEnded;
         private bool _isReleased;

         /// <summary>Completes once the view was closed and the ViewModel released.</summary>
         public Task Over => _over.Task;

         public void Start()
         {
            viewModel.CloseRequested += _onEnd;
            view.Closed += _onEnd;
            LocalizationService.LanguageChanged += _onLanguageChanged;

            view.Show();
            _isShown = true;
            if (_isEnded)
            {
               // Ended while it was being shown, when a view cannot be closed yet.
               _close();
            }
         }

         /// <summary>From any thread, which does not wait.</summary>
         public void PostEnd() => UiThread.Post(_end);

         /// <summary>Once, and nothing is thrown: it may run inside the close of a vault.</summary>
         public void Release()
         {
            if (_isReleased)
            {
               return;
            }

            _isReleased = true;
            viewModel.CloseRequested -= _onEnd;
            view.Closed -= _onEnd;
            LocalizationService.LanguageChanged -= _onLanguageChanged;
            try
            {
               viewModel.OnClosed();
            }
            catch (Exception ex) when (UnexpectedErrors.Log(ex, "Releasing a dialog"))
            {
               // Logged. The caller gets the result all the same.
            }
         }

         private void _onEnd(object? sender, EventArgs e) => _end();

         private void _onLanguageChanged(object? sender, EventArgs e) => (viewModel as ILanguageRefreshable)?.OnLanguageChanged();

         private void _end()
         {
            if (_isEnded)
            {
               return;
            }

            _isEnded = true;
            if (_isShown)
            {
               _close();
            }
         }

         private void _close()
         {
            try
            {
               view.Close();
            }
            catch (Exception ex) when (UnexpectedErrors.Log(ex, "Closing a dialog"))
            {
               // Logged. What stays on screen shows a ViewModel that holds nothing any more.
            }

            Release();
            _over.SetResult();
         }
      }
   }
}
