using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Dialogs
{
   /// <summary>A dialog ready to be shown.</summary>
   /// <param name="ViewModel">What <paramref name="Content"/> is bound to: released once it closes.</param>
   /// <param name="Content">Its view.</param>
   internal sealed record Dialog<TResult>(IDialogViewModel<TResult> ViewModel, DialogContent Content);

   /// <summary>The view of each <see cref="IViewRequest{TResult}"/> that this host can show.</summary>
   internal sealed class ViewRegistry
   {
      private readonly Dictionary<Type, Delegate> _openings = [];

      /// <summary>Shows the requests of type <typeparamref name="TRequest"/>, the only thing a new view needs.</summary>
      /// <param name="create">
      /// Creates the ViewModel, once the user may see its view; <c>null</c> when they may not, or gave up.
      /// </param>
      /// <param name="show">Creates the view, bound to it.</param>
      public void Register<TRequest, TResult, TViewModel>(Func<TRequest, Task<TViewModel?>> create, Func<TViewModel, DialogContent> show)
         where TRequest : IViewRequest<TResult>
         where TViewModel : class, IDialogViewModel<TResult>
      {
         _openings.Add(typeof(TRequest), (Func<IViewRequest<TResult>, Task<Dialog<TResult>?>>)openAsync);

         async Task<Dialog<TResult>?> openAsync(IViewRequest<TResult> request)
         {
            if (await create((TRequest)request).ConfigureAwait(true) is not { } viewModel)
            {
               return null;
            }

            try
            {
               return new(viewModel, show(viewModel));
            }
            catch
            {
               // Never shown, so that nobody would close it: it lets go of what it holds.
               viewModel.OnClosed();
               throw;
            }
         }
      }

      /// <summary>What opens the view of <paramref name="request"/>, or <c>null</c> when it has none.</summary>
      public Func<IViewRequest<TResult>, Task<Dialog<TResult>?>>? Find<TResult>(IViewRequest<TResult> request)
      {
         ArgumentNullException.ThrowIfNull(request);
         return (Func<IViewRequest<TResult>, Task<Dialog<TResult>?>>?)_openings.GetValueOrDefault(request.GetType());
      }
   }
}
