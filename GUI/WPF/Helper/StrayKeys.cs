using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace Upsilon.Apps.Passkey.GUI.WPF.Helper
{
   /// <summary>
   /// Keeps Enter and Escape for the control where they are pressed. A press can open or
   /// close a window or a menu, and the focus moves while the key is still down. Held, Enter
   /// would then answer the question that a button just opened, before anyone reads it.
   /// Released, it would submit the field that has the focus by then. So what a key still
   /// sends once the focus has moved is dropped.
   /// </summary>
   internal static class StrayKeys
   {
      private const long KEY_WAS_DOWN = 1 << 30;

      private static int _installed;

      // The key held down since it was pressed on the control that has the focus.
      private static Key? _pressed;

      /// <summary>Covers every window of the app. Calling it again changes nothing.</summary>
      public static void Install()
      {
         if (Interlocked.Exchange(ref _installed, 1) == 0)
         {
            EventManager.RegisterClassHandler(
               typeof(Window),
               Keyboard.PreviewKeyDownEvent,
               new KeyEventHandler(_onKeyDown));
            EventManager.RegisterClassHandler(
               typeof(Window),
               Keyboard.PreviewKeyUpEvent,
               new KeyEventHandler(_onKeyUp));
            EventManager.RegisterClassHandler(
               typeof(Window),
               Keyboard.GotKeyboardFocusEvent,
               new KeyboardFocusChangedEventHandler(_onFocusMoved),
               handledEventsToo: true);
         }
      }

      private static void _onKeyDown(object sender, KeyEventArgs e)
      {
         if (e.Key is not (Key.Enter or Key.Escape))
         {
            return;
         }

         // What Windows says, not IsRepeat: WPF takes a new press for a repeat when the last
         // release went to another application or to a Windows dialog.
         if ((ComponentDispatcher.CurrentKeyboardMessage.lParam.ToInt64() & KEY_WAS_DOWN) == 0)
         {
            _pressed = e.Key;
         }
         else
         {
            e.Handled = _pressed != e.Key;
         }
      }

      private static void _onKeyUp(object sender, KeyEventArgs e)
      {
         if (e.Key is not (Key.Enter or Key.Escape))
         {
            return;
         }

         if (_pressed == e.Key)
         {
            _pressed = null;
         }
         else
         {
            e.Handled = true;
         }
      }

      // Also when the focus comes back from a context menu or a Windows dialog: they are in
      // no window of the app, so the keys that they hear are not seen here.
      private static void _onFocusMoved(object sender, KeyboardFocusChangedEventArgs e)
      {
         // Down a table, from cell to cell, is what Enter does there: held, it goes on.
         if (e.OldFocus is not DataGridCell || e.NewFocus is not DataGridCell)
         {
            _pressed = null;
         }
      }
   }
}
