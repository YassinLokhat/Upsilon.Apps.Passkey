using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Helper
{
   /// <summary>
   /// Portable <see cref="ICommand"/> that raises <see cref="CanExecuteChanged"/> itself
   /// (no WPF <c>CommandManager</c>).
   /// </summary>
   internal sealed class RelayCommand : ICommand
   {
      private readonly Action<object?> _execute;
      private readonly Predicate<object?>? _canExecute;

      public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
      {
         _execute = execute ?? throw new ArgumentNullException(nameof(execute));
         _canExecute = canExecute;
      }

      public RelayCommand(Action execute, Func<bool>? canExecute = null)
         : this(_ => execute(), canExecute is null ? null : _ => canExecute())
      {
         ArgumentNullException.ThrowIfNull(execute);
      }

      public event EventHandler? CanExecuteChanged;

      public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

      /// <summary>
      /// Runs the action. An error leaves it, unless <see cref="AppServices.Errors"/> is there: it is
      /// then logged, and told there.
      /// </summary>
      public void Execute(object? parameter)
      {
         try
         {
            _execute(parameter);
         }
         catch (Exception ex) when (AppServices.Errors is { } errors && UnexpectedErrors.Log(ex, "A command"))
         {
            _ = errors.TellAsync(ex);
         }
      }

#pragma warning disable CA1030 // Raise* is the conventional ICommand re-query API name
      public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

      public static void NotifyCanExecuteChanged(params RelayCommand[] commands)
      {
         ArgumentNullException.ThrowIfNull(commands);
         foreach (RelayCommand command in commands)
         {
            command.RaiseCanExecuteChanged();
         }
      }
#pragma warning restore CA1030
   }
}
