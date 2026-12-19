namespace Upsilon.Apps.Passkey.Interfaces.Models
{
   public interface IService : IItem
   {
      IUser User { get; }

      string ServiceName { get; set; }

      Uri? Url { get; set; }

      string Notes { get; set; }

      /// <summary>
      /// The service's accounts. Undoing or redoing a change to this list (a
      /// reorder) rebuilds the accounts: hold accounts by
      /// <see cref="IItem.ItemId"/>, not by instance, across Undo and Redo.
      /// </summary>
      IEnumerable<IAccount> Accounts { get; set; }

      IAccount AddAccount(string label, IEnumerable<IIdentifier> identifiers, string password);

      IAccount AddAccount(string label, IEnumerable<IIdentifier> identifiers);

      IAccount AddAccount(IEnumerable<IIdentifier> identifiers, string password);

      IAccount AddAccount(IEnumerable<IIdentifier> identifiers);

      void DeleteAccount(IAccount account);
   }
}
