using System.Text.RegularExpressions;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// One audit-log row. Ciphertext is RSA-hybrid; plaintext lives only after login.
   /// </summary>
   internal sealed partial class Activity : IActivity
   {
      #region IActivity interface

      public DateTime DateTime => new(DateTimeTicks);

      public string ItemId { get; } = string.Empty;

      public string? Username { get; set; }

      public string? ServiceName { get; set; }

      public string? AccountName { get; set; }

      public string? FieldName { get; set; }

      public string? FieldValue { get; set; }

      public string? ParentName { get; set; }

      public ActivityEventType EventType { get; set; } = ActivityEventType.None;

      public bool NeedsReview
      {
         get => _needsReview;
         set
         {
            if (_needsReview == value)
            {
               return;
            }

            _needsReview = value;
            PersistenceDirty = true;
         }
      }

      #endregion

      // True when NeedsReview changed after the ciphertext was produced, so the
      // next sealed persist can rewrite that one row instead of the whole log.
      internal bool PersistenceDirty { get; set; }

      // Stored ciphertext of an entry the vault could not read (see Unreadable).
      // Persisted as is while the row needs review; null for a readable entry.
      internal string? UnreadableCiphertext { get; set; }

      private bool _needsReview = true;

      public long DateTimeTicks { get; set; }

      public Activity(long dateTimeTicks,
         string itemId,
         string? username,
         string? serviceName,
         string? accountName,
         string? fieldName,
         string? fieldValue,
         string? parentName,
         ActivityEventType eventType, bool needsReview)
      {
         DateTimeTicks = dateTimeTicks;
         ItemId = itemId;
         Username = username;
         ServiceName = serviceName;
         AccountName = accountName;
         FieldName = fieldName;
         FieldValue = fieldValue;
         ParentName = parentName;
         EventType = eventType;
         _needsReview = needsReview;
      }

      /// <summary>
      /// Stands for a stored entry that cannot be read: it does not decrypt with
      /// the vault's private key (written with another key pair's public key, or
      /// damaged), or its date cannot be read. Anyone can write an entry, so such
      /// an entry is shown as an <see cref="ActivityEventType.ActivityLogTampered"/>
      /// row to review, dated when the log is loaded. Its ciphertext is kept while
      /// the row needs review, so the log never drops it silently; once the row
      /// is reviewed, this record is stored in its place.
      /// </summary>
      internal static Activity Unreadable(string ciphertext, string? username, long foundTicks)
         => new(foundTicks,
            itemId: string.Empty,
            username,
            serviceName: null,
            accountName: null,
            fieldName: null,
            fieldValue: null,
            parentName: null,
            ActivityEventType.ActivityLogTampered,
            needsReview: true)
         {
            UnreadableCiphertext = ciphertext,
         };

      public Activity(string activity)
      {
         string[] info = _splitUnescapePipes(activity);
         int index = 0;

         if (info.Length > index)
         {
            DateTimeTicks = Convert.ToInt64(info[index], 16);
         }

         index++;
         if (info.Length > index)
         {
            ItemId = info[index];
         }

         index++;
         if (info.Length > index)
         {
            Username = _unescapePipes(info[index]);
         }

         index++;
         if (info.Length > index)
         {
            ServiceName = _unescapePipes(info[index]);
         }

         index++;
         if (info.Length > index)
         {
            AccountName = _unescapePipes(info[index]);
         }

         index++;
         if (info.Length > index
            && byte.TryParse(info[index], out byte eventType))
         {
            EventType = (ActivityEventType)eventType;
         }

         index++;
         if (info.Length > index)
         {
            _needsReview = !string.IsNullOrEmpty(info[index]);
         }

         index++;
         if (info.Length > index)
         {
            string? parent = _unescapePipes(info[index]);
            ParentName = !string.IsNullOrEmpty(parent) ? parent : null;
         }

         index++;
         if (info.Length > index)
         {
            string? fieldName = _unescapePipes(info[index]);
            FieldName = !string.IsNullOrEmpty(fieldName) ? fieldName : null;
         }

         index++;
         if (info.Length > index)
         {
            // FieldValue is the last column; re-join only if a legacy unescaped
            // payload still contains raw pipes (escaped values are a single cell).
            string fieldValue = _unescapePipes(string.Join('|', info[index..])) ?? string.Empty;

            FieldValue = string.IsNullOrEmpty(fieldValue) ? null : fieldValue;
         }
      }

      /// <summary>
      /// Persistence wire format:
      /// ticks|itemId|username|serviceName|accountName|eventType|needsReview|parentName|fieldName|fieldValue
      /// with <c>|</c> escaped as <c>\|</c> inside data. Numeric <see cref="EventType"/>
      /// values are a contract — do not renumber the enum.
      /// </summary>
      public override string ToString()
         => $"{DateTimeTicks:X}" +
            $"|{ItemId}" +
            $"|{_escapePipes(Username)}" +
            $"|{_escapePipes(ServiceName)}" +
            $"|{_escapePipes(AccountName)}" +
            $"|{(int)EventType}" +
            $"|{(NeedsReview ? "1" : "")}" +
            $"|{_escapePipes(ParentName)}" +
            $"|{_escapePipes(FieldName)}" +
            $"|{_escapePipes(FieldValue)}";

      private static string[] _splitUnescapePipes(string source)
         => SplitUnescapePipes().Split(source);

      private static string? _escapePipes(string? source)
         => source?.Replace("|", "\\|", StringComparison.InvariantCulture);

      private static string? _unescapePipes(string? source)
         => source?.Replace("\\|", "|", StringComparison.InvariantCulture);

      [GeneratedRegex(@"(?<!\\)\|")]
      private static partial Regex SplitUnescapePipes();
   }
}
