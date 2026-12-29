using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.Interfaces.Events
{
   /// <summary>
   /// Arguments for <see cref="IDatabase.DatabaseClosed"/>.
   /// </summary>
   /// <param name="loginTimeoutReached">
   /// <see langword="true"/> when the session ended because of inactivity,
   /// <see langword="false"/> when the user (or <see cref="IDisposable.Dispose"/>) closed it.
   /// </param>
   /// <param name="failure">What made the last write fail, or <see langword="null"/>.</param>
   public class LogoutEventArgs(bool loginTimeoutReached, Exception? failure) : EventArgs
   {
      /// <summary>The vault closed, and its last write succeeded.</summary>
      /// <param name="loginTimeoutReached">See <see cref="LoginTimeoutReached"/>.</param>
      public LogoutEventArgs(bool loginTimeoutReached)
         : this(loginTimeoutReached, failure: null)
      {
      }

      /// <summary>
      /// <see langword="true"/> when auto-logout fired; otherwise a deliberate close.
      /// </summary>
      public bool LoginTimeoutReached { get; private set; } = loginTimeoutReached;

      /// <summary>
      /// What made the last write fail: the vault is closed, but its unsaved changes or the
      /// last entries of its activity log may not be in the file. <see langword="null"/> when
      /// everything was written. <see cref="IDatabase.Close"/> throws it too; after an
      /// auto-logout, only this tells it. Its message can hold the path of the vault: do not
      /// show or log it as it is.
      /// </summary>
      public Exception? Failure { get; } = failure;
   }
}
