using System.Text.Json.Serialization;
using Upsilon.Apps.Passkey.Interfaces.Enums;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// One unsaved field edit (or add/delete) waiting in the autosave ZIP entry.
   /// <see cref="Index"/> grows with each edit and gives the replay its order
   /// (earlier versions stored a timestamp there); <see cref="long.MaxValue"/>
   /// means "not yet sequenced".
   /// </summary>
   internal sealed class Change
   {
      public long Index { get; set; } = long.MaxValue;
      public ActivityEventType ActionType { get; set; } = ActivityEventType.None;
      public string ItemId { get; set; } = string.Empty;
      public string FieldName { get; set; } = string.Empty;
      public string? OldValue { get; set; }
      public string NewValue { get; set; } = string.Empty;

      /// <summary>
      /// Place a deleted item had in its list, for the undo that adds it back;
      /// null for the end of the list. Earlier versions ignore it.
      /// </summary>
      [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
      public int? Position { get; set; }

      /// <summary>Where to add the item in a list of <paramref name="count"/> items.</summary>
      public int PositionIn(int count) => Math.Clamp(Position ?? count, 0, count);
   }
}
