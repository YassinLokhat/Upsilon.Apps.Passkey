using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   public sealed partial class Database : IAutoSaveHost, IEditHistoryHost
   {
      ISerializationCenter IAutoSaveHost.SerializationCenter => SerializationCenter;

      void IAutoSaveHost.ResolveActivityNames(string itemId,
         ActivityEventType action,
         out string? username,
         out string? serviceName,
         out string? accountName,
         out string? parentName)
      {
         username = null;
         serviceName = null;
         accountName = null;
         parentName = null;

         if (itemId == User?.ItemId)
         {
            username = User.ToString();
         }
         else if (itemId.StartsWith('S'))
         {
            Service? s = User?.Services.FirstOrDefault(x => x.ItemId == itemId);

            if (s is not null)
            {
               serviceName = s.ToString();
            }
         }
         else if (itemId.StartsWith('A'))
         {
            Account? a = User?.Services.SelectMany(x => x.Accounts).FirstOrDefault(x => x.ItemId == itemId);

            if (a is not null)
            {
               accountName = a.ToString();

               if (action == ActivityEventType.ItemUpdated)
               {
                  parentName = a.Service.ToString();
               }
            }
         }
      }

      void IAutoSaveHost.AddActivity(string itemId,
         string? username,
         string? serviceName,
         string? accountName,
         string? fieldName,
         string? fieldValue,
         string? parentName,
         ActivityEventType eventType,
         bool needsReview)
         => ActivityCenter.AddActivity(itemId,
            username,
            serviceName,
            accountName,
            fieldName,
            fieldValue,
            parentName,
            eventType,
            needsReview);

      void IAutoSaveHost.CancelPendingItemUpdatedActivity(string itemId, string fieldName)
         => ActivityCenter.CancelPendingItemUpdated(itemId, fieldName);

      void IAutoSaveHost.ApplyChange(Change change)
      {
         if (User is null)
         {
            return;
         }

         User.Apply(change);

         // An autosave written before ids were random can add back an item
         // whose id another item holds. Split them at once, the same way at
         // every login, so the changes replayed next find their item.
         User.EnsureUniqueItemIds();
      }

      bool IAutoSaveHost.AutoSaveEntryExists() => FileLocker.Exists(AutoSaveFileEntry);

      void IAutoSaveHost.DeleteAutoSaveEntry() => FileLocker.Delete(AutoSaveFileEntry);

      void IAutoSaveHost.SaveAutoSave(AutoSave autoSave)
         => FileLocker.Save(autoSave, AutoSaveFileEntry, Passkeys);

      void IAutoSaveHost.NotifyEditHistory(Change change, ChangeMergeKind mergeKind, string readableValue, bool needsReview)
         => EditHistory.Record(change, mergeKind, readableValue, needsReview);

      void IEditHistoryHost.ApplyChange(Change change) => User?.Apply(change);

      void IEditHistoryHost.RecordReplay(Change change, string readableValue, bool needsReview)
         => AutoSave.RecordReplay(change, readableValue, needsReview);
   }
}
