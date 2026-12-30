using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// How long something shown over a vault may stay, a question for one: it ends with the
   /// vault, however that closes (logout, lock, auto-logout, deletion).
   /// </summary>
   internal sealed class SessionScope : IDisposable
   {
      private readonly CancellationTokenSource _ended = new();
      private readonly IDatabase _database;

      private SessionScope(IDatabase database)
      {
         _database = database;
         Token = _ended.Token;
         _database.DatabaseClosed += _onDatabaseClosed;

         // DatabaseClosed is raised after the user is cleared: a close that came before the
         // subscription is caught here.
         if (_database.User is null)
         {
            _end();
         }
      }

      /// <summary>What belongs to <paramref name="database"/>, the session's or not.</summary>
      public static SessionScope For(IDatabase database)
      {
         ArgumentNullException.ThrowIfNull(database);
         return new(database);
      }

      /// <summary>
      /// Cancelled once it ended, on the thread that closes the vault: Core's timer thread for an
      /// auto-logout. What it calls only posts to the UI thread. A failure there is logged: the
      /// vault closes all the same.
      /// </summary>
      public CancellationToken Token { get; }

      /// <summary>It ended, even if <see cref="Token"/> does not say it yet: Core clears the user first.</summary>
      public bool HasEnded => Token.IsCancellationRequested || _database.User is null;

      /// <summary>Nothing ends it any more, unless it did already.</summary>
      public void Dispose()
      {
         _database.DatabaseClosed -= _onDatabaseClosed;
         _ended.Dispose();
      }

      private void _onDatabaseClosed(object? sender, LogoutEventArgs e) => _end();

      private void _end()
      {
         try
         {
            _ended.Cancel();
         }
         catch (ObjectDisposedException)
         {
            // Raised on another thread, an event already under way outlives the subscription:
            // whoever used the scope is done with it.
         }
         catch (AggregateException ex)
         {
            // From what a host hooked to the token. Thrown from here, it would keep all who listen
            // after it from learning that the vault closed.
            AppServices.Log.Error($"Ending what is shown over a vault failed: {ErrorText.TraceForLog(ex)}");
         }
      }
   }
}
