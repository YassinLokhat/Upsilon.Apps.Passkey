using System.Windows;

namespace Upsilon.Apps.Passkey.GUI.WPF.Services
{
   /// <summary>
   /// WPF-only window hosting, and the blocking message boxes of code-behind that
   /// cannot await, such as the handler of unhandled exceptions. ViewModels use the
   /// shared async <see cref="Presentation.Services.IDialogService"/>.
   /// </summary>
   internal interface IWindowDialogService
   {
      /// <summary>
      /// Shows the supplied <paramref name="window"/> modally as a child of the
      /// currently active window.
      /// </summary>
      bool? ShowDialog<TWindow>(TWindow window) where TWindow : Window;

      /// <summary>
      /// Shows a window of type <typeparamref name="TWindow"/> non-modally. If a
      /// window of the same type is already open and loaded, it is activated
      /// (after running <paramref name="configure"/>) instead of being recreated.
      /// </summary>
      TWindow ShowSingleton<TWindow>(Func<TWindow> factory, Action<TWindow>? configure = null) where TWindow : Window;

      /// <summary>Returns the singleton window of type <typeparamref name="TWindow"/> currently being tracked, if any.</summary>
      TWindow? GetSingleton<TWindow>() where TWindow : Window;

      /// <summary>Closes the singleton window of type <typeparamref name="TWindow"/> if any, after the windows it owns.</summary>
      void Close<TWindow>() where TWindow : Window;

      /// <summary>Shows a warning dialog with the given message.</summary>
      void Warn(string text, string title);

      /// <summary>Shows an error dialog with the given message.</summary>
      void Error(string text, string title);
   }
}
