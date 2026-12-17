using System.Collections.ObjectModel;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools
{
   /// <summary>
   /// Filters known identifiers (prefix matches first, then substring) for the
   /// insert dialog and handles its keys: Enter (<see cref="Submit"/>), Escape
   /// (<see cref="Cancel"/>) and a pick in the list (<see cref="Pick"/>). The
   /// dialog closes on <see cref="Accept"/> or <see cref="Dismiss"/>.
   /// </summary>
   internal sealed class InsertIdentifierViewModel : ObservableObject, IDialogViewModel<IIdentifier>
   {
      /// <summary>Sentinel type meaning "any identifier type"; never stored in a vault.</summary>
      public static IdentifierType AllIdentifierType => (IdentifierType)byte.MaxValue;

      private readonly IIdentifier[] _identifiers;
      private bool _done;

      public ObservableCollection<string> Identifiers { get; } = [];

      /// <summary>
      /// Type of the identifier, which also filters <see cref="Identifiers"/>.
      /// <see cref="AllIdentifierType"/> lists every type; <see cref="ToIdentifier"/>
      /// then resolves it to a real type.
      /// </summary>
      public IdentifierType Type
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               OnPropertyChanged(nameof(SelectedTypeChoice));
               _refreshIdentifiers();
            }
         }
      }

      /// <summary>The type choices, All included, as glyphs.</summary>
      public IReadOnlyList<IdentifierTypeChoice> TypeChoices { get; } = IdentifierViewModel.FilterTypeChoices;

      /// <summary><see cref="Type"/> as an item of <see cref="TypeChoices"/>, for pickers without a value path.</summary>
      public IdentifierTypeChoice SelectedTypeChoice
      {
         get => TypeChoices.FirstOrDefault(c => c.Type == Type) ?? TypeChoices[0];
         set
         {
            if (value is not null)
            {
               Type = value.Type;
            }
         }
      }

      /// <summary>Empties the typed text.</summary>
      public ICommand ClearCommand { get; }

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

      /// <summary>
      /// Starts on the type of <paramref name="identifier"/>, or on All when
      /// there is none or its type is unknown.
      /// </summary>
      public InsertIdentifierViewModel(IEnumerable<IIdentifier> identifiers, IIdentifier? identifier)
      {
         _identifiers = [.. identifiers ?? []];
         Identifier = identifier?.Value ?? string.Empty;
         Type = identifier is not null && Enum.IsDefined(identifier.Type) ? identifier.Type : AllIdentifierType;
         ClearCommand = new RelayCommand(() => Identifier = string.Empty);
         _refreshIdentifiers();
      }

      /// <summary>Raised once, by <see cref="Accept"/> or <see cref="Dismiss"/>: the host closes the view.</summary>
      public event EventHandler? CloseRequested;

      /// <summary>
      /// The identifier chosen by <see cref="Accept"/>, taken when it was called;
      /// null when the view was dismissed or closed otherwise.
      /// </summary>
      public IIdentifier? Result { get; private set; }

      /// <summary>
      /// The typed identifier, never of type <see cref="AllIdentifierType"/>: with
      /// All, it takes the type of a known identifier with the same value, else
      /// the type <see cref="IdentifierTypeDetector"/> finds.
      /// </summary>
      public IIdentifier ToIdentifier()
      {
         string value = Identifier.Trim();
         return new Identifier(Enum.IsDefined(Type) ? Type : _knownOrDetectedType(value), value);
      }

      /// <summary>
      /// Enter: picks the first listed identifier, or accepts the typed text when
      /// the list is empty.
      /// </summary>
      public void Submit()
      {
         if (Identifiers.Count != 0)
         {
            Pick(Identifiers[0]);
         }
         else
         {
            Accept();
         }
      }

      /// <summary>Escape: dismisses the view when the text is already empty, and empties it.</summary>
      public void Cancel()
      {
         if (Identifier.Length == 0)
         {
            Dismiss();
         }

         Identifier = string.Empty;
      }

      /// <summary>Takes <paramref name="identifier"/> from the list and accepts it.</summary>
      public void Pick(string identifier)
      {
         Identifier = identifier;
         Accept();
      }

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

      private IdentifierType _knownOrDetectedType(string value)
         => _identifiers.FirstOrDefault(x => Enum.IsDefined(x.Type) && string.Equals(x.Value, value, StringComparison.Ordinal))?.Type
            ?? IdentifierTypeDetector.Detect(value);
   }
}
