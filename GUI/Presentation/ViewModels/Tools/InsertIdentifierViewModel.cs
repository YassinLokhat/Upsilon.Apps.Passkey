using System.Collections.ObjectModel;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools
{
   /// <summary>
   /// Filters known identifiers (prefix matches first, then substring) for the
   /// insert dialog, which closes on <see cref="Accept"/> or <see cref="Dismiss"/>.
   /// </summary>
   internal sealed class InsertIdentifierViewModel : ObservableObject, IDialogViewModel<IIdentifier>
   {
      /// <summary>Sentinel type meaning "any identifier type"; never stored in a vault.</summary>
      public static IdentifierType AllIdentifierType => (IdentifierType)byte.MaxValue;

      private readonly IIdentifier[] _identifiers;
      private bool _done;

      public ObservableCollection<string> Identifiers { get; } = [];

      public IdentifierType Type
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               _refreshIdentifiers();
            }
         }
      }

      public string Identifier
      {
         get;
         set
         {
            value ??= string.Empty;

            if (SetProperty(ref field, value))
            {
               _refreshIdentifiers();
            }
         }
      } = string.Empty;

      public InsertIdentifierViewModel(IEnumerable<IIdentifier> identifiers, IIdentifier? identifier)
      {
         _identifiers = [.. identifiers ?? []];
         Identifier = identifier?.Value ?? string.Empty;
         Type = identifier?.Type ?? IdentifierType.Username;
         _refreshIdentifiers();
      }

      /// <summary>Raised once, by <see cref="Accept"/> or <see cref="Dismiss"/>: the host closes the view.</summary>
      public event EventHandler? CloseRequested;

      /// <summary>
      /// The identifier chosen by <see cref="Accept"/>, taken when it was called;
      /// null when the view was dismissed or closed otherwise.
      /// </summary>
      public IIdentifier? Result { get; private set; }

      public IIdentifier ToIdentifier() => new Identifier(Type, Identifier.Trim());

      /// <summary>
      /// Chooses <see cref="ToIdentifier"/> and closes the view. Only the first
      /// call to Accept or <see cref="Dismiss"/> counts.
      /// </summary>
      public void Accept()
         => _complete(ToIdentifier());

      /// <summary>
      /// Closes the view without an identifier. Only the first call to
      /// <see cref="Accept"/> or Dismiss counts.
      /// </summary>
      public void Dismiss()
         => _complete(null);

      /// <summary>Nothing to release: a later <see cref="Accept"/> or <see cref="Dismiss"/> does nothing.</summary>
      public void OnClosed()
         => _done = true;

      private void _complete(IIdentifier? result)
      {
         if (_done)
         {
            return;
         }

         _done = true;
         Result = result;
         CloseRequested?.Invoke(this, EventArgs.Empty);
      }

      private void _refreshIdentifiers()
      {
         Identifiers.Clear();

         IEnumerable<IIdentifier> typed = _identifiers?.Where(x => _typeMatches(x.Type)) ?? [];
         IEnumerable<string> start = typed
            .Where(x => x.Value.StartsWith(Identifier, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Value);
         IEnumerable<string> contains = typed
            .Where(x => x.Value.Contains(Identifier, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Value);

         foreach (string match in start.Concat(contains).Distinct())
         {
            Identifiers.Add(match);
         }
      }

      private bool _typeMatches(IdentifierType type)
         => Type == AllIdentifierType || Type == type;
   }
}
