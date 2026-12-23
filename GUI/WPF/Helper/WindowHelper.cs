using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;

namespace Upsilon.Apps.Passkey.GUI.WPF.Helper
{
   /// <summary>
   /// Window chrome: wait cursor, theme brushes, tab order, and closing windows
   /// with the ones they own.
   /// </summary>
   internal static class WindowHelper
   {
      /// <summary>
      /// Wait-cursor convention used instead of a dedicated IsBusy DP on every window.
      /// </summary>
      public static bool GetIsBusy(this Window window)
      {
         return window.Cursor == Cursors.Wait;
      }

      public static void SetIsBusy(this Window window, bool isBusy)
      {
         window.Cursor = isBusy ? Cursors.Wait : Cursors.Arrow;
      }

      public static bool GetIsBusy(this UserControl control)
      {
         return Window.GetWindow(control).GetIsBusy();
      }

      /// <summary>
      /// Binds the window's background and foreground to the theme brushes and sets a
      /// depth-first tab order after Loaded (the visual tree it walks exists by then).
      /// </summary>
      public static void PostLoadSetup(this Window window)
      {
         // TargetType=Window styles do not apply to subclasses.
         window.SetResourceReference(Control.BackgroundProperty, "BackgroundBrush");
         window.SetResourceReference(Control.ForegroundProperty, "ForegroundBrush");
         ComputeTabIndex(window);
      }

      public static void ComputeTabIndex(this Window window)
      {
         int tabIndex = 0;
         _computeTabIndex(window, ref tabIndex);
      }

      private static void _computeTabIndex(DependencyObject depObj, ref int tabIndex)
      {
         if (depObj == null)
         {
            return;
         }

         for (int i = 0; i < VisualTreeHelper.GetChildrenCount(depObj); i++)
         {
            DependencyObject ithChild = VisualTreeHelper.GetChild(depObj, i);

            if (ithChild is Control control)
            {
               control.TabIndex = tabIndex++;
            }

            _computeTabIndex(ithChild, ref tabIndex);
         }
      }

      /// <summary>
      /// Closes this modal window, after the windows it owns
      /// (<see cref="CloseOwnedWindows"/>). Does nothing once it closes or the
      /// dispatcher shuts down, nor before it is loaded: setting
      /// <see cref="Window.DialogResult"/> then throws.
      /// </summary>
      public static void CloseModal(this Window window, bool isClosing)
      {
         if (isClosing || !window.IsLoaded || window.Dispatcher.HasShutdownStarted)
         {
            return;
         }

         Teardown.RunAll(window.CloseOwnedWindows, () => window.DialogResult = true);
      }

      /// <summary>
      /// Closes the windows this one owns, deepest first. Closing the owner alone
      /// is not enough: Windows destroys its owned windows without closing them,
      /// and WPF then never ends a modal one's <see cref="Window.ShowDialog"/>,
      /// so that call, and every modal loop under it, never returns.
      /// </summary>
      public static void CloseOwnedWindows(this Window owner) => owner.OwnedWindows.OfType<Window>().CloseAll();

      /// <summary>
      /// Closes these windows, each after the ones it owns
      /// (<see cref="CloseOwnedWindows"/>). One that fails to close keeps no other open.
      /// </summary>
      public static void CloseAll(this IEnumerable<Window> windows)
         // Listed first: closing a window removes it from its owner's and the application's lists.
         => Teardown.RunAll([.. windows.Select<Window, Action>(static window => window.CloseWithOwnedWindows)]);

      /// <summary>Closes this window after the ones it owns, also when one of these fails to close.</summary>
      public static void CloseWithOwnedWindows(this Window window)
         => Teardown.RunAll(window.CloseOwnedWindows, () => _close(window));

      private static void _close(Window window)
      {
         try
         {
            window.Close();
         }
         catch (InvalidOperationException)
         {
            // Already closing: its own close ends its modal loop.
         }
      }
   }
}
