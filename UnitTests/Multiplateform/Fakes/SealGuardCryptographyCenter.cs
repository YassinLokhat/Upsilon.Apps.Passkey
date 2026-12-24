using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes
{
   /// <summary>
   /// Delegates to <see cref="UnitTestsHelper.CryptographyCenter"/>. While
   /// <see cref="AllowedKeys"/> is set, sealing with any other keys fails as a
   /// write to disk would, before anything is written: a save that would seal
   /// the vault with new passkeys fails at its commit, while the autosave
   /// (sealed with the current keys) is still written. <see cref="SlowHashing"/>
   /// runs before each slow hash, so a test can act while a save stretches
   /// new passkeys, <see cref="EncryptingAsymmetrically"/> before each
   /// asymmetric encryption, so a test can hold an edit while it records its
   /// activity, and <see cref="DecryptingAsymmetrically"/> before each
   /// asymmetric decryption, on several threads at once, so a test can act
   /// while a login reads the activity log.
   /// </summary>
   internal sealed class SealGuardCryptographyCenter : ICryptographyCenter
   {
      private readonly ICryptographyCenter _inner = UnitTestsHelper.CryptographyCenter;

      public string[]? AllowedKeys { get; set; }

      public Action? SlowHashing { get; set; }

      public Action? EncryptingAsymmetrically { get; set; }

      public Action? DecryptingAsymmetrically { get; set; }

      public KdfParameters DefaultSlowHashParameters => _inner.DefaultSlowHashParameters;

      public int HashLength => _inner.HashLength;

      public string GetHash(string source) => _inner.GetHash(source);

      public string GetSlowHash(string source, KdfParameters parameters)
      {
         SlowHashing?.Invoke();
         return _inner.GetSlowHash(source, parameters);
      }

      public void EnsureSufficientSlowHashParameters(KdfParameters parameters) => _inner.EnsureSufficientSlowHashParameters(parameters);

      public string EncryptSymmetrically(string source, IEnumerable<string> passwords)
      {
         string[] keys = [.. passwords];

         if (AllowedKeys is not null
            && !keys.SequenceEqual(AllowedKeys, StringComparer.Ordinal))
         {
            throw new IOException("Injected failure: sealing with keys the test does not allow.");
         }

         return _inner.EncryptSymmetrically(source, keys);
      }

      public string DecryptSymmetrically(string source, IEnumerable<string> passwords) => _inner.DecryptSymmetrically(source, passwords);

      public void GenerateRandomKeys(out string publicKey, out string privateKey) => _inner.GenerateRandomKeys(out publicKey, out privateKey);

      public string EncryptAsymmetrically(string source, string key)
      {
         EncryptingAsymmetrically?.Invoke();
         return _inner.EncryptAsymmetrically(source, key);
      }

      public string DecryptAsymmetrically(string source, string key)
      {
         DecryptingAsymmetrically?.Invoke();
         return _inner.DecryptAsymmetrically(source, key);
      }

      public string GetPublicKey(string privateKey) => _inner.GetPublicKey(privateKey);

      public string Sign(string source, string privateKey) => _inner.Sign(source, privateKey);

      public bool Verify(string source, string signature, string publicKey) => _inner.Verify(source, signature, publicKey);
   }
}
