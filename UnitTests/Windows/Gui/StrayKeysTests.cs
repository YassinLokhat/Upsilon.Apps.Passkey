using FluentAssertions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using Upsilon.Apps.Passkey.GUI.WPF.Helper;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// Enter and Escape act only on the control where they are pressed
   /// (<see cref="StrayKeys"/>). The keys are sent as the messages that Windows sends:
   /// they say whether the key was already down.
   /// </summary>
   [STATestClass]
   [DoNotParallelize]
   public sealed class StrayKeysTests
   {
      private const int WM_KEYDOWN = 0x0100;
      private const int WM_KEYUP = 0x0101;

      [TestInitialize]
      public void Initialize() => StrayKeys.Install();

      [TestMethod]
      /*
       * Enter, held down on a button, repeats and is then released in the window that the
       * button opened. That window is neither answered nor submitted before a new press.
      */
      public void EnterHeldOnAButton_LeavesTheWindowItOpensUnanswered()
      {
         List<string> done = [];
         string[] heldKey = [];
         Button open = new();
         Window window = _offScreen(open);
         TextBox field = _field(done, "submitted");
         Button yes = new() { IsDefault = true };
         yes.Click += (_, _) => done.Add("answered");
         Window question = _offScreen(new StackPanel { Children = { field, yes } });
         question.Loaded += (_, _) => _ = question.Dispatcher.BeginInvoke(() =>
         {
            _ = field.Focus();
            _repeat(question, Key.Enter);
            _repeat(question, Key.Enter);
            _release(question, Key.Enter);
            heldKey = [.. done];

            _press(question, Key.Enter);
            _release(question, Key.Enter);
            question.Close();
         });
         open.Click += (_, _) =>
         {
            done.Add("opened");
            _ = question.ShowDialog();
         };

         try
         {
            window.Show();
            _ = open.Focus();
            _press(window, Key.Enter);

            _ = heldKey.Should().Equal("opened");
            _ = done.Should().Equal("opened", "answered", "submitted");
         }
         finally
         {
            window.Close();
         }
      }

      [TestMethod]
      [DataRow(Key.Enter)]
      [DataRow(Key.Escape)]
      /*
       * The key that answers a message is released over the field behind it: the field gets
       * nothing. Otherwise Enter would submit it again and bring the same message back.
      */
      public void KeyThatAnswersAMessage_DoesNotReachTheFieldBehind(Key key)
      {
         List<string> done = [];
         TextBox field = _field(done, "submitted");
         Window window = _offScreen(field);
         Button ok = new() { IsDefault = true, IsCancel = true };
         Window message = _offScreen(ok);
         ok.Click += (_, _) => done.Add("answered");
         message.Loaded += (_, _) => _ = message.Dispatcher.BeginInvoke(() =>
         {
            _press(message, key);
            message.Close();
         });

         try
         {
            window.Show();
            _ = field.Focus();
            _ = message.ShowDialog();
            _ = field.IsKeyboardFocused.Should().BeTrue();
            _release(window, key);
            _ = done.Should().Equal("answered");

            _press(window, key);
            _release(window, key);
            _ = done.Should().Equal("answered", "submitted");
         }
         finally
         {
            window.Close();
         }
      }

      [TestMethod]
      /*
       * The press moves the focus inside its window, as the alerts button does when it opens
       * its menu: held, Enter does not press what has the focus by then.
      */
      public void EnterHeldOnAButton_DoesNotPressWhereTheFocusGoes()
      {
         List<string> done = [];
         Button next = new();
         next.Click += (_, _) => done.Add("next");
         Button first = new();
         first.Click += (_, _) =>
         {
            done.Add("first");
            _ = next.Focus();
         };
         Window window = _offScreen(new StackPanel { Children = { first, next } });

         try
         {
            window.Show();
            _ = first.Focus();
            _press(window, Key.Enter);
            _repeat(window, Key.Enter);
            _release(window, Key.Enter);
            _ = done.Should().Equal("first");

            _press(window, Key.Enter);
            _release(window, Key.Enter);
            _ = done.Should().Equal("first", "next");
         }
         finally
         {
            window.Close();
         }
      }

      [TestMethod]
      /*
       * A Windows dialog, or a context menu, takes the focus, hears the release and the next
       * press, then gives the focus back while the key is down. The button that opened it is
       * not pressed again.
      */
      public void EnterHeldInAWindowsDialog_DoesNotOpenItAgain()
      {
         int opened = 0;
         Button button = new();
         button.Click += (_, _) =>
         {
            opened++;
            Keyboard.ClearFocus();
            _ = button.Focus();
         };
         Window window = _offScreen(button);

         try
         {
            window.Show();
            _ = button.Focus();
            _press(window, Key.Enter);
            _repeat(window, Key.Enter);
            _release(window, Key.Enter);
            _ = opened.Should().Be(1);

            _press(window, Key.Enter);
            _ = opened.Should().Be(2);
         }
         finally
         {
            window.Close();
         }
      }

      [TestMethod]
      /*
       * On its control, a key held down repeats as before, whatever other key is released
       * meanwhile: "Move up" goes on while Enter is down. So does the way down a table.
      */
      public void EnterHeld_RepeatsOnItsButton_AndDownATable()
      {
         int clicks = 0;
         Button button = new();
         button.Click += (_, _) => clicks++;
         DataGrid table = new()
         {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            ItemsSource = Enumerable.Range(0, 9),
            Columns = { new DataGridTextColumn { Binding = new Binding { Mode = BindingMode.OneWay } } },
         };
         Window window = _offScreen(new StackPanel { Children = { button, table } });

         try
         {
            window.Show();
            _ = button.Focus();
            _press(window, Key.Enter);
            _repeat(window, Key.Enter);
            _release(window, Key.Escape);
            _repeat(window, Key.Enter);
            _release(window, Key.Enter);
            _ = clicks.Should().Be(3);

            _ = ((UIElement)table.Columns[0].GetCellContent(table.Items[0]).Parent).Focus();
            _press(window, Key.Enter);
            _repeat(window, Key.Enter);
            _repeat(window, Key.Enter);
            _release(window, Key.Enter);
            _ = table.CurrentItem.Should().Be(3);
         }
         finally
         {
            window.Close();
         }
      }

      /// <summary>A field that acts when the key is released, as the app's do.</summary>
      private static TextBox _field(List<string> done, string what)
      {
         TextBox field = new();
         field.KeyUp += (_, _) => done.Add(what);
         return field;
      }

      private static void _press(Window window, Key key) => _send(window, key, WM_KEYDOWN, 0x00000001);

      private static void _repeat(Window window, Key key) => _send(window, key, WM_KEYDOWN, 0x40000001);

      private static void _release(Window window, Key key) => _send(window, key, WM_KEYUP, 0xC0000001);

      private static void _send(Window window, Key key, int what, uint lParam)
      {
         MSG message = new()
         {
            hwnd = new WindowInteropHelper(window).Handle,
            message = what,
            wParam = KeyInterop.VirtualKeyFromKey(key),
            lParam = unchecked((int)lParam),
         };
         _ = ComponentDispatcher.RaiseThreadMessage(ref message);
      }

      private static Window _offScreen(UIElement content) => new()
      {
         Content = content,
         Width = 160,
         Height = 90,
         WindowStartupLocation = WindowStartupLocation.Manual,
         Left = -10000,
         Top = -10000,
         ShowInTaskbar = false,
      };
   }
}
