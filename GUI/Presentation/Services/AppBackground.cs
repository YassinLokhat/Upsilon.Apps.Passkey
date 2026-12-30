using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// What happens when the app leaves the screen and comes back. Leaving hides the
   /// secrets and puts the last changes in a safe place. Coming back after
   /// <see cref="AppSettings.BackgroundLockSeconds"/> closes the vault, or what was opened at the
   /// login, before anything is shown: not earlier, since the system may suspend a hidden app
   /// halfway through.
   /// <para>
   /// The longer of two clocks counts. Setting the device's clock back does not shorten
   /// the time away, nor does a steady clock that stops while the device sleeps. Against
   /// both at once, the host gives a clock that counts the sleep (<see cref="AppServices.Time"/>).
   /// </para>
   /// <para>
   /// Nothing is thrown from here: a failure would leave a callback of the system, and end
   /// the process. Each step is logged when it fails, and the next one runs. UI thread only.
   /// </para>
   /// </summary>
   internal sealed class AppBackground : IDisposable
   {
      /// <summary>How long the vault stays open behind a system picker that the app opened.</summary>
      private static readonly TimeSpan _pickerLimit = TimeSpan.FromMinutes(2);

      /// <summary>
      /// A picker hides the app at once. One that never opened must not lengthen a later
      /// departure of the user's own.
      /// </summary>
      private static readonly TimeSpan _pickerOpening = TimeSpan.FromSeconds(10);

      private readonly IAppLifecycle _lifecycle;
      private readonly TimeProvider _time;
      private Instant? _pickerExpectedAt;
      private Departure? _departure;

      // From a lock until the app has the focus: before, Android refuses to clear the
      // clipboard, and nobody can know what it holds.
      private bool _isClipboardInDoubt;

      /// <summary>Follows the app from now on, until <see cref="Dispose"/>.</summary>
      /// <param name="lifecycle">The host's signals.</param>
      /// <param name="time">Both clocks; defaults to <see cref="AppServices.Time"/>.</param>
      public AppBackground(IAppLifecycle lifecycle, TimeProvider? time = null)
      {
         ArgumentNullException.ThrowIfNull(lifecycle);

         _lifecycle = lifecycle;
         _time = time ?? AppServices.Time;
         _lifecycle.EnteredBackground += _onEnteredBackground;
         _lifecycle.Resumed += _onResumed;
         _lifecycle.FocusGained += _onFocusGained;
      }

      /// <summary>
      /// The app leaves the screen: hide what is secret, and store what is being typed.
      /// Raised before the pending changes are written.
      /// </summary>
      public event EventHandler? Leaving;

      /// <summary>
      /// The user comes back too late, with a vault open or not: what was opened at the login goes
      /// (<see cref="SessionScope.Capture"/>). Raised before the vault is locked, so that what the
      /// login then says about it stays.
      /// </summary>
      public event EventHandler? ReturnedLate;

      /// <summary>
      /// The vault was locked on the way back, but the clipboard may still hold what was copied
      /// from it: once the app has the focus, the system refuses to clear it all the same. Raised
      /// while the vault's view may still be closing. The login learns by itself that the last
      /// changes could not be saved.
      /// </summary>
      public event EventHandler? ClipboardNotCleared;

      /// <summary>
      /// The host calls it right before it opens a system picker, which hides the app: the
      /// vault then stays open for two minutes, or the user's own delay when it is longer.
      /// Counts for the next departure only, when it comes at once.
      /// </summary>
      public void ExpectPicker() => _pickerExpectedAt = _now();

      public void Dispose()
      {
         _lifecycle.EnteredBackground -= _onEnteredBackground;
         _lifecycle.Resumed -= _onResumed;
         _lifecycle.FocusGained -= _onFocusGained;
         Leaving = null;
         ReturnedLate = null;
         ClipboardNotCleared = null;
      }

      private void _onEnteredBackground(object? sender, EventArgs e)
      {
         bool isForPicker = _pickerExpectedAt is { } expectedAt && _elapsedSince(expectedAt) < _pickerOpening;
         _pickerExpectedAt = null;

         // A signal that comes twice does not start the time away again.
         _departure ??= new Departure(_now(), isForPicker);

         _tellAll(Leaving, "Hiding the app");

         // On this thread: the system does not kill the process before this returns, so the
         // last changes are on the device by then.
         _run(static () => AppServices.Session.Database?.FlushPendingChanges(), "Writing the pending changes");

         // Not waited for: a folder can be slow, and a write that is cut short is finished at
         // the next start. It also reports the changes that the line above could not write.
         _run(static () => _ = AppServices.Session.FlushToSourceAsync(), "Sending the vault to its folder");
      }

      private void _onResumed(object? sender, EventArgs e) => _lockIfAwayTooLong();

      private void _onFocusGained(object? sender, EventArgs e)
      {
         // In case the system did not announce the return.
         _lockIfAwayTooLong();

         // It also tries again what was refused as the vault closed.
         Exception? failure = _run(static () => AppServices.Clipboard?.ClearIfDue(), "Clearing the clipboard");
         if (_isClipboardInDoubt && (failure is not null || AppServices.Clipboard?.PendingClear is { IsBlocked: true }))
         {
            _ = _run(() => ClipboardNotCleared?.Invoke(this, EventArgs.Empty), "Reporting a clipboard that was not cleared");
         }

         _isClipboardInDoubt = false;
      }

      private void _lockIfAwayTooLong()
      {
         if (_departure is not { } departure)
         {
            return;
         }

         _departure = null;
         if (_elapsedSince(departure.At) < _limitOf(departure))
         {
            return;
         }

         _tellAll(ReturnedLate, "Closing what was left open");
         if (AppServices.Session.Database is null)
         {
            return;
         }

         AppServices.Log.Info("Session locked after staying in the background.");
         _isClipboardInDoubt = true;
         _ = _run(static () => AppServices.Session.EndSession(), "Locking the session");
      }

      private static TimeSpan _limitOf(Departure departure)
      {
         int seconds = AppServices.Settings?.Current.BackgroundLockSeconds ?? AppSettings.DEFAULT_BACKGROUND_LOCK_SECONDS;
         TimeSpan limit = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, AppSettings.MAX_BACKGROUND_LOCK_SECONDS));
         return departure.IsForPicker && limit < _pickerLimit ? _pickerLimit : limit;
      }

      private Instant _now() => new(_time.GetTimestamp(), _time.GetUtcNow());

      private TimeSpan _elapsedSince(Instant start)
      {
         TimeSpan steady = _time.GetElapsedTime(start.Timestamp);
         TimeSpan wall = _time.GetUtcNow() - start.Utc;
         return steady > wall ? steady : wall;
      }

      // One that fails does not keep the others from hearing it.
      private void _tellAll(EventHandler? listeners, string name)
      {
         foreach (EventHandler listener in Delegate.EnumerateInvocationList(listeners))
         {
            _ = _run(() => listener(this, EventArgs.Empty), name);
         }
      }

      /// <returns>What made the step fail, if it did.</returns>
      private static Exception? _run(Action step, string name)
      {
         Exception? failure = null;
         try
         {
            step();
         }
         catch (Exception ex) when (_log(ex, name))
         {
            failure = ex;
         }

         return failure;
      }

      private static bool _log(Exception exception, string name)
      {
         AppServices.Log.Error($"{name} failed: {ErrorText.ForLog(exception)}");
         return true;
      }

      /// <summary>One moment, on both clocks.</summary>
      private readonly record struct Instant(long Timestamp, DateTimeOffset Utc);

      private readonly record struct Departure(Instant At, bool IsForPicker);
   }
}
