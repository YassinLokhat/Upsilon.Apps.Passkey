using System.Text.Json;
using System.Text.Json.Serialization;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Counts the rows of an activity log while it is read: a log over
   /// <see cref="ResourceBudgets.MaxActivityEntries"/> is refused at that point.
   /// Read whole, the millions of rows that a forged file of a few KB can hold
   /// would take gigabytes.
   /// </summary>
   internal sealed class ActivityRowsConverter : JsonConverter<List<string>>
   {
      public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
      {
         if (reader.TokenType != JsonTokenType.StartArray)
         {
            throw new JsonException("The rows of the activity log are not a list.");
         }

         List<string> rows = [];

         while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
         {
            if (rows.Count == ResourceBudgets.MaxActivityEntries)
            {
               throw new CorruptedSourceException(
                  $"Activity log has more than {ResourceBudgets.MaxActivityEntries} entries.");
            }

            // Like any other row that cannot be read, a null one is shown to the user.
            rows.Add(reader.GetString() ?? string.Empty);
         }

         return rows;
      }

      public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
         => JsonSerializer.Serialize(writer, value, options);
   }
}
