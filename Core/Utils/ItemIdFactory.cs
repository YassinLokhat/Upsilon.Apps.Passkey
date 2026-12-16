using System.Globalization;
using System.Security.Cryptography;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Makes the <c>ItemId</c> of services and accounts. Its first character is
   /// the type prefix that autosave replay dispatches on; the rest has the
   /// shape of an <see cref="ICryptographyCenter.GetHash(string)"/> result.
   /// </summary>
   internal static class ItemIdFactory
   {
      internal const char ServicePrefix = 'S';
      internal const char AccountPrefix = 'A';

      /// <summary>
      /// Makes a new id from random bytes. Ids used to be hashed from the
      /// service name, or from the account label and identifiers, so two items
      /// made alike shared one, and autosave, Undo and replay mixed them up.
      /// </summary>
      internal static string New(char prefix, ICryptographyCenter cryptographyCenter)
         => prefix + cryptographyCenter.GetHash(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

      /// <summary>
      /// Gives each of <paramref name="items"/> an id of its own. An item keeps
      /// its id when the id starts with <paramref name="prefix"/> and no
      /// earlier item holds it; any other item takes
      /// <c>prefix + GetHash(id + "#" + k)</c>, with the first k not taken. The
      /// same items always get the same ids: a repair made at login is made
      /// again at the next one, with or without a Save in between, so the
      /// autosaved changes made on a repaired item still find it.
      /// </summary>
      internal static void MakeUnique<T>(IEnumerable<T> items,
         char prefix,
         Action<T, string> setItemId,
         ICryptographyCenter cryptographyCenter)
         where T : IItem
      {
         HashSet<string> taken = new(StringComparer.Ordinal);
         List<T> others = [];

         foreach (T item in items)
         {
            // The first item holding a well-formed id keeps it. The test records
            // the id as taken, so it runs here, in order, not in a Where.
            bool keepsItsId = item.ItemId.StartsWith(prefix) && taken.Add(item.ItemId);

            if (!keepsItsId)
            {
               others.Add(item);
            }
         }

         foreach (T item in others)
         {
            string itemId;
            int k = 0;

            do
            {
               k++;
               itemId = prefix + cryptographyCenter.GetHash(item.ItemId + "#" + k.ToString(CultureInfo.InvariantCulture));
            }
            while (!taken.Add(itemId));

            setItemId(item, itemId);
         }
      }
   }
}
