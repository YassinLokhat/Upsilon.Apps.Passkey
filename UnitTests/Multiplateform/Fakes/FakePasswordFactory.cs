using System.Collections.Concurrent;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes
{
   /// <summary>
   /// Deterministic leak-check double so alert-scan tests never hit the network.
   /// Optional <see cref="LeakGate"/> / <see cref="ThrowOnLeakCheck"/> control
   /// the slow phase for two-phase scan regression tests.
   /// </summary>
   internal sealed class FakePasswordFactory : IPasswordFactory
   {
      private readonly HashSet<string> _leaked = new(StringComparer.Ordinal);

      public string UpperAlphabetic => "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
      public string LowerAlphabetic => "abcdefghijklmnopqrstuvwxyz";
      public string Numeric => "0123456789";
      public string SpecialChars => "!@#";

      /// <summary>
      /// Whether <see cref="PasswordLeakedOffline"/> answers (as an attached
      /// offline filter would) or returns <see langword="null"/>.
      /// </summary>
      public bool HasLocalFilter { get; set; }

      /// <summary>Every password a leak check would have sent online (hash prefix).</summary>
      public ConcurrentQueue<string> OnlineChecks { get; } = new();

      /// <summary>
      /// When set, every <see cref="PasswordLeakedAsync"/> awaits this task
      /// before returning (lets tests observe the local publish phase first).
      /// </summary>
      public TaskCompletionSource<bool>? LeakGate { get; set; }

      /// <summary>
      /// When true, <see cref="PasswordLeakedAsync"/> throws
      /// <see cref="InvalidOperationException"/> (non-<c>NullValueException</c>).
      /// </summary>
      public bool ThrowOnLeakCheck { get; set; }

      public void MarkLeaked(string password) => _ = _leaked.Add(password);

      public string GeneratePassword(int length, string alphabet, bool checkIfLeaked = true)
         => alphabet.Length == 0 || length <= 0 ? string.Empty : new string(alphabet[0], length);

      public Task<string> GeneratePasswordAsync(int length, string alphabet, bool checkIfLeaked = true, CancellationToken cancellationToken = default)
         => Task.FromResult(GeneratePassword(length, alphabet, checkIfLeaked));

      public bool PasswordLeaked(string password)
      {
         OnlineChecks.Enqueue(password);
         return _leaked.Contains(password);
      }

      public bool? PasswordLeakedOffline(string password)
         => HasLocalFilter ? _leaked.Contains(password) : null;

      public async Task<bool> PasswordLeakedAsync(string password, CancellationToken cancellationToken = default)
      {
         OnlineChecks.Enqueue(password);

         if (ThrowOnLeakCheck)
         {
            throw new InvalidOperationException("Simulated leak-check failure.");
         }

         if (LeakGate is not null)
         {
            _ = await LeakGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
         }

         return _leaked.Contains(password);
      }
   }
}
