using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// How long something on screen may stay, a question for one. Over a vault, it ends with the
   /// vault, however that closes (logout, lock, auto-logout, deletion). At the login, it ends when
   /// the user comes back too late to a hidden app (<see cref="AppBackground.ReturnedLate"/>).
   /// </summary>
   internal sealed class SessionScope : IDisposable
   {
      private readonly CancellationTokenSource _ended = new();
      private readonly IDatabase? _database;
      private readonly AppBackground? _background;

      private SessionScope(IDatabase? database, AppBackground? background)
      {
         _database = database;
         _background = background;
         Token = _ended.Token;
         _background?.ReturnedLate += _onReturnedLate;
         _database?.DatabaseClosed += _onDatabaseClosed;

         // DatabaseClosed is raised after the user is cleared: a close that came before the
         // subscription is caught here.
         if (HasEnded)
         {
            _end();
         }
      }

      /// <summary>
      /// What belongs to the open vault, or to the login when there is none: a view, a question.
      /// Taken before the ViewModel is created: a vault that closes meanwhile takes it along.
      /// </summary>
      public static SessionScope Capture()
         => AppServices.Session.Database is { } database ? new(database, null) : new(null, AppServices.Background);

      /// <summary>
      /// <see cref="Capture"/> for a message that only tells something. At the login nothing ends
      /// it, so that it is read: it may be about the vault that has just closed.
      /// </summary>
      public static SessionScope CaptureForMessage()
         => AppServices.Session.Database is { User: not null } database ? new(database, null) : new(null, null);

      /// <summary>What belongs to <paramref name="database"/>, the session's or not.</summary>
      public static SessionScope For(IDatabase database)
      {
         ArgumentNullException.ThrowIfNull(database);
         return new(database, null);
      }

      /// <summary>
      /// Cancelled once it ended, on the thread that closes the vault: Core's timer thread for an
      /// auto-logout. What it calls only posts to the UI thread. A failure there is logged: the
      /// vault closes all the same.
      /// </summary>
      public CancellationToken Token { get; }

      /// <summary>It ended, even if <see cref="Token"/> does not say it yet: Core clears the user first.</summary>
      public bool HasEnded => Token.IsCancellationRequested || _database is { User: null };

      /// <summary>Nothing ends it any more, unless it did already.</summary>
      public void Dispose()
      {
         _background?.ReturnedLate -= _onReturnedLate;
         _database?.DatabaseClosed -= _onDatabaseClosed;
         _ended.Dispose();
      }

      private void _onDatabaseClosed(object? sender, LogoutEventArgs e) => _end();

      private void _onReturnedLate(object? sender, EventArgs e) => _end();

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
            AppServices.Log.Error($"Ending what was on screen failed: {ErrorText.TraceForLog(ex)}");
         }
      }
   }
}
