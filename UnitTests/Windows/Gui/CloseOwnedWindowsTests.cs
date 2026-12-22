using FluentAssertions;
using System.Windows;
using System.Windows.Threading;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;
using Upsilon.Apps.Passkey.GUI.WPF.Services;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// Windows destroys the windows an owner owns without closing them, and WPF
   /// then never returns from a modal one's <see cref="Window.ShowDialog"/>. At
   /// auto-logout with the credentials prompt open, the vault window's
   /// <see cref="Window.ShowDialog"/> never returned, so the login window never
   /// came back. Owned windows close first, deepest first, and every loop ends.
   /// </summary>
   [STATestClass]
   [DoNotParallelize]
   public sealed class CloseOwnedWindowsTests
   {
      private readonly List<Window> _windows = [];
      private readonly List<string> _closing = [];

      [TestCleanup]
      public void Cleanup()
      {
         // A closed window ignores Close.
         foreach (Window window in _windows)
         {
            window.Close();
         }
      }

      [TestMethod]
      public void SessionEnd_EndsEveryModalLoopOverTheVault_DeepestFirst()
      {
         Window vault = _track(new Window(), "vault");
         Window settings = _track(new Window(), "settings");
         Window prompt = _track(new Window(), "prompt");
         bool? settingsResult = null;
         bool? promptResult = null;

         // As in the client: User settings opens from the vault window's loop,
         // its credentials prompt from the settings' loop, and the session ends
         // while the prompt's loop runs.
         _onLoaded(vault, () =>
         {
            settings.Owner = vault;
            settingsResult = settings.ShowDialog();
         });
         _onLoaded(settings, () =>
         {
            prompt.Owner = settings;
            promptResult = prompt.ShowDialog();
         });
         _onLoaded(prompt, () => vault.CloseModal(false));

         bool? vaultResult = _showDialog(vault, out bool timedOut);

         _ = timedOut.Should().BeFalse("every modal loop ends with its window");
         _ = _closing.Should().Equal("prompt", "settings", "vault");
         _ = promptResult.Should().BeFalse();
         _ = settingsResult.Should().BeFalse();
         _ = vaultResult.Should().BeTrue();
      }

      [TestMethod]
      public void ClosingASingleton_EndsTheModalLoopItOwns()
      {
         DialogService dialogs = new();
         SingletonWindow singleton = dialogs.ShowSingleton(() => _track(new SingletonWindow(), "singleton"));
         Window prompt = _track(new Window(), "prompt");
         prompt.Owner = singleton;
         _onLoaded(prompt, dialogs.Close<SingletonWindow>);

         bool? promptResult = _showDialog(prompt, out bool timedOut);

         _ = timedOut.Should().BeFalse("the prompt's modal loop ends with its window");
         _ = _closing.Should().Equal("prompt", "singleton");
         _ = promptResult.Should().BeFalse();
         _ = dialogs.GetSingleton<SingletonWindow>().Should().BeNull();
      }

      [TestMethod]
      public void WindowThatFailsToClose_KeepsNoOtherOpen()
      {
         Window owner = _track(new Window(), "owner");
         owner.Show();
         Window failing = _track(new Window { Owner = owner }, "failing");
         _ = _track(new Window { Owner = owner }, "other");
         failing.Closing += static (_, _) => throw new NotSupportedException();

         Action close = owner.CloseWithOwnedWindows;

         _ = close.Should().Throw<NotSupportedException>("the failure is still reported");
         _ = _closing.Should().Equal("failing", "other", "owner");
      }

      [TestMethod]
      public void CloseModal_BeforeTheWindowLoads_DoesNothing()
      {
         Window vault = _track(new Window(), "vault");

         vault.CloseModal(isClosing: false);

         _ = _closing.Should().BeEmpty("WPF refuses a dialog result then");
      }

      [TestMethod]
      public void CloseModal_OnceTheWindowCloses_LeavesItsResultAlone()
      {
         Window vault = _track(new Window(), "vault");
         _onLoaded(vault, () =>
         {
            vault.CloseModal(isClosing: true);
            vault.Close();
         });

         bool? result = _showDialog(vault, out bool timedOut);

         _ = timedOut.Should().BeFalse();
         _ = result.Should().BeFalse("only the user's close ended the dialog");
      }

      private TWindow _track<TWindow>(TWindow window, string name) where TWindow : Window
      {
         // Off screen and out of the taskbar: nothing flashes on the desktop.
         window.Width = 160;
         window.Height = 90;
         window.WindowStartupLocation = WindowStartupLocation.Manual;
         window.Left = -10000;
         window.Top = -10000;
         window.ShowInTaskbar = false;
         window.Closing += (_, _) => _closing.Add(name);
         _windows.Add(window);
         return window;
      }

      // Runs the step from the dispatcher once the window is loaded: a modal it
      // opens runs inside this window's loop.
      private static void _onLoaded(Window window, Action step)
         => window.Loaded += (_, _) => _ = window.Dispatcher.BeginInvoke(step);

      // A loop that is never released ends after a delay, so a regression fails
      // the test instead of hanging the run.
      private static bool? _showDialog(Window window, out bool timedOut)
      {
         bool expired = false;
         DispatcherTimer safety = new() { Interval = TimeSpan.FromSeconds(10) };
         safety.Tick += (_, _) =>
         {
            safety.Stop();
            expired = true;
            Dispatcher.ExitAllFrames();
         };
         safety.Start();

         try
         {
            bool? result = window.ShowDialog();
            timedOut = expired;
            return result;
         }
         finally
         {
            safety.Stop();
         }
      }

      private sealed class SingletonWindow : Window
      {
      }
   }
}
