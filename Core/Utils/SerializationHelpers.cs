using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Serialization helpers used by autosave (clone-by-JSON, structural equality).
   /// </summary>
   public static class SerializationHelpers
   {
      public static string SerializeWith<T>(this T obj, ISerializationCenter serializationCenter) where T : notnull
      {
         ArgumentNullException.ThrowIfNull(serializationCenter);

         return serializationCenter.Serialize(obj);
      }

      public static T DeserializeTo<T>(this string serializedString, ISerializationCenter serializationCenter) where T : notnull
      {
         ArgumentNullException.ThrowIfNull(serializationCenter);

         return serializationCenter.Deserialize<T>(serializedString);
      }

      /// <summary>
      /// Reads a text recorded in autosave. A null one is empty: earlier versions
      /// imported a file that holds some, and their unsaved changes still do.
      /// </summary>
      internal static string DeserializeToText(this string serializedString, ISerializationCenter serializationCenter)
      {
         try
         {
            return serializedString.DeserializeTo<string>(serializationCenter);
         }
         catch (NullValueException)
         {
            return string.Empty;
         }
      }

      /// <summary>
      /// Round-trips <paramref name="source"/> through JSON so nested collections
      /// become a deep copy rather than a shared reference.
      /// </summary>
      public static T CloneWith<T>(this T source, ISerializationCenter serializationCenter) where T : notnull
      {
         return source.SerializeWith(serializationCenter).DeserializeTo<T>(serializationCenter);
      }

      /// <summary>
      /// Structural inequality via serialized form (order-sensitive). Used to
      /// decide whether an edit should create an autosave <c>Change</c>.
      /// </summary>
      public static bool AreDifferent(this ISerializationCenter serializationCenter, object object1, object object2)
      {
         return object1.SerializeWith(serializationCenter) != object2.SerializeWith(serializationCenter);
      }
   }
}
