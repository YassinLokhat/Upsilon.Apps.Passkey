using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.WPF.Helper
{
   /// <summary>
   /// Sends what the user copies or cuts in a text box, and the rows they copy in a grid,
   /// through the app's clipboard (<see cref="ClipboardPolicy.CopySelection"/>). WPF's own
   /// commands write to Windows directly: the copy is never cleared, and it goes to the
   /// clipboard history and the cloud clipboard.
   /// <para>
   /// The handlers run before WPF's, for the keyboard (Ctrl+C, Ctrl+X, Ctrl+Insert,
   /// Shift+Delete) and for the field's menu. The Copy and Cut keys that some keyboards
   /// have come through each window (<see cref="AddKeys"/>). <see cref="TextBoxBase.Copy"/>
   /// and <see cref="TextBoxBase.Cut"/>, called from code, do not go through a command: do
   /// not use them. A password box copies nothing.
   /// </para>
   /// </summary>
   internal static class SelectionCopy
   {
      private const int WM_APPCOMMAND = 0x0319;
      private const int APPCOMMAND_COPY = 36;
      private const int APPCOMMAND_CUT = 37;

      private static int _installed;

      /// <summary>Covers every text box and grid of the app. Calling it again changes nothing.</summary>
      public static void Install()
      {
         if (Interlocked.Exchange(ref _installed, 1) == 0)
         {
            EventManager.RegisterClassHandler(
               typeof(TextBox),
               CommandManager.PreviewExecutedEvent,
               new ExecutedRoutedEventHandler(_onTextBoxCommand));
            EventManager.RegisterClassHandler(
               typeof(DataGrid),
               CommandManager.PreviewExecutedEvent,
               new ExecutedRoutedEventHandler(_onDataGridCommand));
         }
      }

      /// <summary>
      /// Covers the Copy and Cut keys that some keyboards have, in <paramref name="window"/>.
      /// They come as a window message, for which WPF runs its own commands without the
      /// event that the other handlers wait for. Call on SourceInitialized.
      /// </summary>
      public static void AddKeys(Window window)
      {
         IntPtr handle = new WindowInteropHelper(window).Handle;
         if (handle != IntPtr.Zero && HwndSource.FromHwnd(handle) is HwndSource source)
         {
            source.AddHook(_onWindowMessage);
         }
      }

      /// <summary>
      /// Runs the command of a Copy or Cut key on <paramref name="focused"/>, as its
      /// shortcut does. <see langword="false"/> for any other key.
      /// </summary>
      internal static bool TryRunKey(IntPtr lParam, IInputElement? focused)
      {
         // The key is in the high word, below four bits that name the device.
         RoutedUICommand? command = ((lParam.ToInt64() >> 16) & 0x0FFF) switch
         {
            APPCOMMAND_COPY => ApplicationCommands.Copy,
            APPCOMMAND_CUT => ApplicationCommands.Cut,
            _ => null,
         };

         command?.Execute(null, focused);
         return command is not null;
      }

      private static IntPtr _onWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
      {
         // Handled even when nothing is copied: WPF would run its own command.
         handled = msg == WM_APPCOMMAND && TryRunKey(lParam, Keyboard.FocusedElement);
         return handled ? 1 : 0;
      }

      private static void _onTextBoxCommand(object sender, ExecutedRoutedEventArgs e)
      {
         TextBox box = (TextBox)sender;

         if (ReferenceEquals(e.Command, ApplicationCommands.Copy))
         {
            e.Handled = true;
            _ = ClipboardPolicy.CopySelection(box.SelectedText);
         }
         else if (ReferenceEquals(e.Command, ApplicationCommands.Cut) && !box.IsReadOnly)
         {
            e.Handled = true;

            // Refused by Windows: the text stays in the field, the only place that has it.
            if (ClipboardPolicy.CopySelection(box.SelectedText))
            {
               box.SelectedText = string.Empty;
            }
         }
      }

      private static void _onDataGridCommand(object sender, ExecutedRoutedEventArgs e)
      {
         // In a text box of the grid, the command is for its text, not for the rows.
         if (ReferenceEquals(e.Command, ApplicationCommands.Copy) && e.OriginalSource is not TextBoxBase)
         {
            e.Handled = true;
            _ = ClipboardPolicy.CopySelection(_selectedRows((DataGrid)sender));
         }
      }

      // The text WPF would write (the app's grids select whole rows): one line per row,
      // from top to bottom, and the visible columns in the order shown, separated by tabs.
      // Without its HTML and CSV versions: the app's clipboard only holds text.
      private static string _selectedRows(DataGrid grid)
      {
         HashSet<object> selected = [.. grid.SelectedItems.Cast<object>()];
         DataGridColumn[] columns =
         [
            .. Enumerable.Range(0, grid.Columns.Count)
               .Select(grid.ColumnFromDisplayIndex)
               .Where(static column => column.Visibility == Visibility.Visible),
         ];
         StringBuilder text = new();

         foreach (object item in grid.Items.Cast<object>().Where(selected.Contains))
         {
            DataGridRowClipboardEventArgs row = new(item, 0, columns.Length - 1, isColumnHeadersRow: false);
            row.ClipboardRowContent.AddRange(columns.Select(column
               => new DataGridClipboardCellContent(item, column, column.OnCopyingCellClipboardContent(item))));
            _ = text.Append(row.FormatClipboardCellValues(DataFormats.UnicodeText));
         }

         return text.ToString();
      }
   }
}
