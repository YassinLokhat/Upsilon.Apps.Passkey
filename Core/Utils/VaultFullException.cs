namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// Thrown when a write would take the vault over a ceiling of
   /// <see cref="ResourceBudgets"/>, and the next read would refuse it: nothing is
   /// written. A host only sees an <see cref="IOException"/>.
   /// </summary>
   internal sealed class VaultFullException : IOException
   {
      public VaultFullException() : base() { }
      public VaultFullException(string message) : base(message) { }
      public VaultFullException(string message, Exception innerException) : base(message, innerException) { }
   }
}
