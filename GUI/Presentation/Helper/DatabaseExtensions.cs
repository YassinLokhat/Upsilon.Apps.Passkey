using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Helper
{
   internal static class DatabaseExtensions
   {
      /// <summary>
      /// Closes the vault. A last write that fails is logged, not thrown: the vault is closed
      /// all the same, and <see cref="LogoutEventArgs.Failure"/> has told the login. Thrown, it
      /// would end an Android app in the middle of a logout.
      /// </summary>
      public static void CloseQuietly(this IDatabase database)
      {
         ArgumentNullException.ThrowIfNull(database);

         ToldFailure told = new();
         database.DatabaseClosed += told.OnDatabaseClosed;
         try
         {
            database.Close();
         }
         catch (Exception ex)
         {
            // Not an exception filter: it would run before the finally block that raises the event.
            if (!ReferenceEquals(ex, told.Failure))
            {
               throw;
            }

            AppServices.Log.Error($"The last write of a vault failed: {ErrorText.ForLog(ex)}");
         }
         finally
         {
            database.DatabaseClosed -= told.OnDatabaseClosed;
         }
      }

      private sealed class ToldFailure
      {
         public Exception? Failure { get; private set; }

         public void OnDatabaseClosed(object? sender, LogoutEventArgs e) => Failure = e.Failure;
      }
   }
}
