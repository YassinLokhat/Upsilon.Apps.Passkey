using FluentAssertions;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// Copy and Cut in a text box, and Copy on the rows of a grid, write to the app's
   /// clipboard, and WPF's own command does not run (<see cref="SelectionCopy"/>). The
   /// tests execute the commands, as the shortcuts and the field's menu do.
   /// </summary>
   [STATestClass]
   [DoNotParallelize]
   public sealed class SelectionCopyTests
   {
      private const int WM_APPCOMMAND = 0x0319;

      [TestInitialize]
      public void Initialize()
      {
         GuiTestServices.Install();
         SelectionCopy.Install();
      }

      [TestCleanup]
      public void Cleanup() => GuiTestServices.Reset();

      [TestMethod]
      /*
       * What is selected is copied with a delay, the fixed one here since no vault is
       * open, and stays in its field.
      */
      public void Copy_WritesTheSelection_WithItsDelay()
      {
         TextBox box = _box();
         Func<int> wpfCommands = _countWpfCommands(box);

         ApplicationCommands.Copy.Execute(null, box);

         _ = GuiTestServices.Clipboard.Texts.Should().Equal("secret");
         _ = GuiTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter));
         _ = box.Text.Should().Be("my secret");
         _ = wpfCommands().Should().Be(0);
      }

      [TestMethod]
      /*
       * A cut is a copy that also leaves its field. The clear can take the text off the
       * clipboard before it is pasted: the field's own undo brings it back.
      */
      public void Cut_AlsoRemovesTheSelection_WhichUndoRestores()
      {
         TextBox box = _box();
         Func<int> wpfCommands = _countWpfCommands(box);

         ApplicationCommands.Cut.Execute(null, box);

         _ = GuiTestServices.Clipboard.Texts.Should().Equal("secret");
         _ = GuiTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter));
         _ = box.Text.Should().Be("my ");
         _ = wpfCommands().Should().Be(0);

         _ = box.Undo().Should().BeTrue();
         _ = box.Text.Should().Be("my secret");
      }

      [TestMethod]
      /*
       * Another program holds the clipboard: the text cut is not written, so it stays in
       * its field.
      */
      public void Cut_RefusedByWindows_KeepsTheText()
      {
         ((ClipboardServiceAdapter)AppServices.Clipboard!).IsHeld = true;
         TextBox box = _box();
         Func<int> wpfCommands = _countWpfCommands(box);

         ApplicationCommands.Cut.Execute(null, box);

         _ = GuiTestServices.Clipboard.Texts.Should().BeEmpty();
         _ = box.Text.Should().Be("my secret");
         _ = wpfCommands().Should().Be(0);
      }

      [TestMethod]
      /*
       * A read-only field, such as the default folder of the app settings, can be copied
       * but not cut.
      */
      public void ReadOnlyBox_IsCopiedButNotCut()
      {
         TextBox box = _box();
         box.IsReadOnly = true;

         ApplicationCommands.Cut.Execute(null, box);

         _ = GuiTestServices.Clipboard.Texts.Should().BeEmpty();
         _ = box.Text.Should().Be("my secret");

         ApplicationCommands.Copy.Execute(null, box);

         _ = GuiTestServices.Clipboard.Texts.Should().Equal("secret");
      }

      [TestMethod]
      /*
       * The rows are written from top to bottom, whatever the order they were selected
       * in, with the visible columns in the order shown, as WPF does. A column without
       * text to copy (a button) stays empty.
      */
      public void Copy_OnAGrid_WritesTheSelectedRows()
      {
         Row[] rows = [new("a", "1"), new("b", "2"), new("c", "3")];
         DataGrid grid = new() { AutoGenerateColumns = false, ItemsSource = rows };
         grid.Columns.Add(new DataGridTextColumn { Binding = new Binding(nameof(Row.Name)) });
         grid.Columns.Add(new DataGridTextColumn { Binding = new Binding(nameof(Row.Name)), Visibility = Visibility.Collapsed });
         grid.Columns.Add(new DataGridTemplateColumn());
         grid.Columns.Add(new DataGridTextColumn { Binding = new Binding(nameof(Row.Value)) });
         grid.Columns[3].DisplayIndex = 0;
         _ = grid.SelectedItems.Add(rows[2]);
         _ = grid.SelectedItems.Add(rows[0]);
         Func<int> wpfCommands = _countWpfCommands(grid);

         ApplicationCommands.Copy.Execute(null, grid);

         _ = GuiTestServices.Clipboard.Texts.Should().Equal("1\ta\t\r\n3\tc\t\r\n");
         _ = GuiTestServices.Clipboard.LastAutoClearAfter.Should().Be(TimeSpan.FromSeconds(ClipboardPolicy.NoVaultAutoClearAfter));
         _ = wpfCommands().Should().Be(0);
      }

      [TestMethod]
      /*
       * In a text box inside a grid, the text selected is copied, not the grid's rows.
      */
      public void Copy_InATextBoxOfAGrid_WritesItsText()
      {
         TextBox box = _box();
         DataGrid grid = new() { AutoGenerateColumns = false };
         _ = grid.Items.Add(box);

         ApplicationCommands.Copy.Execute(null, box);

         _ = GuiTestServices.Clipboard.Texts.Should().Equal("secret");
      }

      [TestMethod]
      /*
       * Every command of a text box passes by the handler: the others go on to WPF.
      */
      public void OtherCommands_ReachWpf()
      {
         TextBox box = _box();
         Func<int> wpfCommands = _countWpfCommands(box);

         ApplicationCommands.SelectAll.Execute(null, box);

         _ = box.SelectedText.Should().Be("my secret");
         _ = wpfCommands().Should().Be(1);
         _ = GuiTestServices.Clipboard.Texts.Should().BeEmpty();
      }

      [TestMethod]
      [DataRow(36, "my secret", DisplayName = "Copy")]
      [DataRow(37, "my ", DisplayName = "Cut")]
      [DataRow(0x8000 + 37, "my ", DisplayName = "Cut, from a mouse")]
      /*
       * The Copy and Cut keys that some keyboards have: WPF would run its own command for
       * them, without the event that the handlers wait for.
      */
      public void DedicatedKey_ActsAsItsShortcut(int key, string left)
      {
         TextBox box = _box();
         Func<int> wpfCommands = _countWpfCommands(box);

         _ = SelectionCopy.TryRunKey(new IntPtr(key << 16), box).Should().BeTrue();

         _ = GuiTestServices.Clipboard.Texts.Should().Equal("secret");
         _ = box.Text.Should().Be(left);
         _ = wpfCommands().Should().Be(0);
      }

      [TestMethod]
      /*
       * The other keys of that kind, Paste here, go on to WPF. A Copy key does not, even
       * when nothing has the focus.
      */
      public void OtherKeys_ReachWpf()
      {
         TextBox box = _box();

         _ = SelectionCopy.TryRunKey(new IntPtr(38 << 16), box).Should().BeFalse();
         _ = SelectionCopy.TryRunKey(new IntPtr(36 << 16), focused: null).Should().BeTrue();

         _ = GuiTestServices.Clipboard.Texts.Should().BeEmpty();
         _ = box.Text.Should().Be("my secret");
      }

      [TestMethod]
      /*
       * Each window with the app's chrome takes these keys before WPF does. The window
       * has its handle but is not shown, so nothing has the focus and nothing is copied.
      */
      public void WindowWithTheChrome_TakesTheDedicatedKeys()
      {
         Window window = new();
         StrataChrome.SetUseSystemCommands(window, true);

         try
         {
            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();

            _ = _sendMessage(handle, WM_APPCOMMAND, IntPtr.Zero, new IntPtr(36 << 16)).ToInt64().Should().Be(1);
         }
         finally
         {
            window.Close();
         }

         _ = GuiTestServices.Clipboard.Texts.Should().BeEmpty();
      }

      [DllImport("user32.dll", EntryPoint = "SendMessageW")]
      [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
      private static extern IntPtr _sendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

      /// <summary>A box that holds "my secret", with "secret" selected.</summary>
      private static TextBox _box()
      {
         TextBox box = new() { Text = "my secret" };

         // WPF records an undo only in a box that has its template, as on screen.
         box.BeginInit();
         box.EndInit();
         _ = box.ApplyTemplate();

         box.Select(3, 6);
         return box;
      }

      /// <summary>How often a command reached WPF's own handlers on <paramref name="element"/>.</summary>
      private static Func<int> _countWpfCommands(UIElement element)
      {
         int count = 0;
         element.AddHandler(CommandManager.ExecutedEvent, new ExecutedRoutedEventHandler((_, _) => count++), handledEventsToo: true);
         return () => count;
      }

      private sealed record Row(string Name, string Value);
   }
}
