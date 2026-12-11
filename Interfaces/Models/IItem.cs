namespace Upsilon.Apps.Passkey.Interfaces.Models
{
   public interface IItem
   {
      /// <summary>
      /// The item's id: unique in the vault and kept for the item's life. Its
      /// first character gives the type: <c>U</c> user, <c>S</c> service,
      /// <c>A</c> account. Services and accounts get a random one; an id an
      /// older version gave to several items is replaced at login for all but
      /// the first.
      /// </summary>
      string ItemId { get; }

      IDatabase Database { get; }

      /// <summary>
      /// Whether this item has any unsaved autosave change.
      /// </summary>
      bool HasChanged();
   }
}
