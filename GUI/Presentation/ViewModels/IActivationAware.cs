namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels
{
   /// <summary>
   /// ViewModel that acts only while its view is the one in use, such as the
   /// password generator, which copies a new password only then. The host
   /// keeps <see cref="IsActive"/>: <c>true</c> while the view's window is the
   /// active one (desktop) or its page is on top of an app in the foreground
   /// (phone), <c>false</c> before the app goes to the background. It is never
   /// set after <see cref="IDialogViewModel{TResult}.OnClosed"/>.
   /// </summary>
   internal interface IActivationAware
   {
      bool IsActive { get; set; }
   }
}
