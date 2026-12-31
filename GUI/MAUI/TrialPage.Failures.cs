#if DEBUG
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   // Buttons that fail, each in its own way: the app must go on, except for the last one, tell the user
   // that a command failed, and the log must say where each error comes from, never its message. Before
   // them, what goes when the app comes back too late, and a question that is given up. In English only:
   // a Release build has none of them.
   internal sealed partial class TrialPage
   {
      partial void _addFailures()
      {
         Label state = new();
         _content.Children.Add(state);

         _add("New user").Clicked += static async (_, _) => _ = await _dialogs.ShowAsync(new UserSettingsRequest()).ConfigureAwait(true);
         _add("Generate a password").Clicked += async (_, _) =>
         {
            string? password = await _dialogs.ShowAsync(new GeneratePasswordRequest()).ConfigureAwait(true);
            state.Text = password is null ? "No password" : "A password";
         };
         _add("Replace this page after a late return").Clicked += (_, _) =>
         {
            AppServices.Background?.ReturnedLate += _replace;
            state.Text = "This page goes after a late return.";
         };
         _add("Ask, and give up after 2 s").Clicked += async (_, _) =>
         {
            using CancellationTokenSource giveUp = new(TimeSpan.FromSeconds(2));
            DialogResult answer = await _dialogs.ConfirmAsync("Yes, or no?", "Two seconds", DialogButtons.YesNoCancel, cancellationToken: giveUp.Token).ConfigureAwait(true);
            state.Text = $"The answer is: {answer}";
         };
         _add("Refuse to clear the clipboard").Clicked += (_, _) =>
         {
            _clipboard.Refuses = !_clipboard.Refuses;
            state.Text = $"The clipboard refuses: {_clipboard.Refuses}";
         };
         _add("Fail in a command").Command = new RelayCommand(_fail);
         _add("Fail in an async command").Command = new AsyncRelayCommand(_failLaterAsync);
         _add("Fail in a click").Clicked += (_, _) => _fail();
         _add("Fail in an async click").Clicked += async (_, _) => await _failLaterAsync().ConfigureAwait(true);
         _add("Fail in a posted action").Clicked += (_, _) => _ = Task.Run(static () => UiThread.Post(_fail));
         _add("Fail in each tick").Clicked += (_, _) => _tick(state);
         _add("Fail in a task nobody waits for").Clicked += (_, _) => _forget();
         _add("End the app: fail on another thread").Clicked += (_, _) => ThreadPool.QueueUserWorkItem(static _ => _fail());
      }

      private Button _add(string text)
      {
         Button button = new() { Text = text };
         _content.Children.Add(button);
         return button;
      }

      // As the page of a vault that is locked meanwhile.
      private void _replace(object? sender, EventArgs e)
      {
         AppServices.Background?.ReturnedLate -= _replace;
         TrialPage page = new();
         LastResort.Watch(page);
         Window?.Page = page;
      }

      private static void _tick(Label state)
      {
         IUiTimer? timer = AppServices.Timers?.Create();
         if (timer is null)
         {
            return;
         }

         int ticks = 0;
         timer.Interval = TimeSpan.FromMilliseconds(500);
         timer.Tick += (_, _) =>
         {
            state.Text = $"Tick {++ticks}";
            if (ticks == 5)
            {
               timer.Dispose();
            }

            _fail();
         };
         timer.Start();
      }

      // The runtime only tells it once the task is collected.
      private static void _forget()
      {
         _ = Task.Run(_fail);
         _ = Task.Run(static async () =>
         {
            await Task.Delay(500).ConfigureAwait(false);
            GC.Collect();
            GC.WaitForPendingFinalizers();
         });
      }

      private static async Task _failLaterAsync()
      {
         await Task.Delay(50).ConfigureAwait(true);
         _fail();
      }

      private static void _fail() => throw new InvalidOperationException("This text must not be in any log.");
   }
}
#endif
