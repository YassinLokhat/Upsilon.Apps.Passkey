using Upsilon.Apps.Passkey.GUI.Presentation.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels
{
   /// <summary>
   /// ViewModel of a view a host shows for an <see cref="IViewRequest{TResult}"/>.
   /// The host closes the view when <see cref="CloseRequested"/> is raised, calls
   /// <see cref="OnClosed"/> once the view is closed, whatever closed it (the
   /// ViewModel, the user, a cancelled token, the end of the session), then
   /// reads <see cref="Result"/>.
   /// </summary>
   /// <typeparam name="TResult">Value the view returns when it closes.</typeparam>
   internal interface IDialogViewModel<out TResult>
   {
      /// <summary>
      /// Raised when the ViewModel is done (Insert, the last factor matched, the
      /// QR code expired, Save): the host closes the view.
      /// </summary>
      event EventHandler? CloseRequested;

      /// <summary>
      /// What the view returns, read once it is closed: <c>default</c> until the
      /// ViewModel completes, or <c>true</c> from the start for a view that only
      /// shows something (QR code, settings, activities, alerts). Never cleared by
      /// <see cref="OnClosed"/>.
      /// </summary>
      TResult? Result { get; }

      /// <summary>
      /// Releases what the view held (timers, secrets, subscriptions). Called once
      /// the view is closed; calling it again does nothing.
      /// </summary>
      void OnClosed();
   }

   /// <summary>
   /// ViewModel of a view shown at most once, next to the others (activities,
   /// alerts): a new request re-targets the view already open instead of
   /// opening another. <see cref="IDialogViewModel{TResult}.Result"/> is
   /// <c>true</c>, the view having been shown.
   /// </summary>
   /// <typeparam name="TRequest">Request the view answers.</typeparam>
   internal interface ISingletonDialogViewModel<in TRequest> : IDialogViewModel<bool>
      where TRequest : IViewRequest<bool>
   {
      /// <summary>Applies <paramref name="request"/> to the view, just created or already open.</summary>
      void Apply(TRequest request);
   }
}
