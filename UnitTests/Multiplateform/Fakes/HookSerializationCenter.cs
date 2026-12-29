using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes
{
   /// <summary>
   /// Delegates to <see cref="UnitTestsHelper.SerializationCenter"/>, and calls
   /// <see cref="Serializing"/> with each value before serializing it, so a
   /// test can act at a precise point of a save, and <see cref="Deserializing"/>
   /// with the type of each value before reading it, so a test can make a login
   /// fail. <see cref="Rewriting"/> changes the text of each value, so a test can
   /// store what no session writes.
   /// </summary>
   public sealed class HookSerializationCenter : ISerializationCenter
   {
      private readonly ISerializationCenter _inner = UnitTestsHelper.SerializationCenter;

      public Action<object>? Serializing { get; set; }

      public Action<Type>? Deserializing { get; set; }

      public Func<string, string>? Rewriting { get; set; }

      public string Serialize<T>(T toSerialize) where T : notnull
      {
         Serializing?.Invoke(toSerialize);
         string text = _inner.Serialize(toSerialize);
         return Rewriting?.Invoke(text) ?? text;
      }

      public T Deserialize<T>(string toDeserialize) where T : notnull
      {
         Deserializing?.Invoke(typeof(T));
         return _inner.Deserialize<T>(toDeserialize);
      }
   }
}
