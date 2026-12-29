using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools
{
   /// <summary>What the credentials prompt does after a factor is submitted.</summary>
   internal enum CredentialEntryStep
   {
      /// <summary>Nothing was taken (blank input, or the sequence already completed): the input stays.</summary>
      Ignored,

      /// <summary>
      /// The factor was taken, right or wrong alike, so the prompt gives no hint
      /// about which factor was wrong: the host clears the inputs and asks for the next one.
      /// </summary>
      Next,

      /// <summary>The last factor matched: <see cref="CredentialsConfirmationViewModel.CloseRequested"/> was raised.</summary>
      Completed,
   }

   /// <summary>
   /// Progressive credential re-entry for create / update / delete / open User Settings.
   /// Mistakes intentionally poison the in-dialog sequence until Escape resets it
   /// (same no-rollback rule as progressive login — not a UX defect).
   /// <para>
   /// Expected factors are kept only as HMAC-SHA256 digests under a random
   /// per-dialog key: no plaintext is retained, and the fixed-time digest
   /// comparison does not depend on the factor lengths.
   /// </para>
   /// <para>
   /// When the last factor matches, <see cref="Result"/> becomes <c>true</c> and
   /// <see cref="CloseRequested"/> is raised, once: the host closes the view.
   /// </para>
   /// </summary>
   internal sealed class CredentialsConfirmationViewModel : ObservableObject, IDialogViewModel<bool>, ILanguageRefreshable
   {
      private byte[]? _key;
      private byte[][]? _expected;
      private int _acceptedCount;

      /// <summary>
      /// Set on the first mismatched factor until <see cref="ClearCredentials"/> (Escape).
      /// </summary>
      private bool _poisoned;

      public CredentialsConfirmationViewModel(IEnumerable<string> credentials, bool isNew)
      {
         ArgumentNullException.ThrowIfNull(credentials);
         IsNew = isNew;
         _key = RandomNumberGenerator.GetBytes(32);
         _expected = [.. credentials.Select(x => _digest(_key, x))];
         Title = _title();
      }

      /// <summary>Whether the credentials were just chosen, or are those of the open vault.</summary>
      public bool IsNew { get; }

      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      }

      public bool IsAwaitingPasskeys
      {
         get;
         set
         {
            if (SetProperty(ref field, value))
            {
               OnPropertyChanged(nameof(CredentialsLabel));
            }
         }
      }

      public string CredentialsLabel => IsAwaitingPasskeys ? Strings.Label_Password : Strings.Label_Username;

      /// <summary>Raised once, when the last factor matches: the host closes the view.</summary>
      public event EventHandler? CloseRequested;

      /// <summary>
      /// <c>true</c> once every factor matched, in order. Neither Escape nor
      /// <see cref="OnClosed"/> clears it.
      /// </summary>
      public bool Result { get; private set; }

      public void OnLanguageChanged()
      {
         Title = _title();
         OnPropertyChanged(nameof(CredentialsLabel));
      }

      /// <summary>
      /// Clears poison and accepted count so the sequence can restart (Escape — not dialog cancel).
      /// </summary>
      public void ClearCredentials()
      {
         _acceptedCount = 0;
         _poisoned = false;
         IsAwaitingPasskeys = false;
      }

      /// <summary>Wipes the digests and key once the dialog closes; later input never matches.</summary>
      public void ReleaseExpectedCredentials()
      {
         if (_expected is null)
         {
            return;
         }

         foreach (byte[] digest in _expected)
         {
            CryptographicOperations.ZeroMemory(digest);
         }

         CryptographicOperations.ZeroMemory(_key);
         _expected = null;
         _key = null;
         ClearCredentials();
      }

      /// <summary>Calls <see cref="ReleaseExpectedCredentials"/>; <see cref="Result"/> is kept.</summary>
      public void OnClosed()
         => ReleaseExpectedCredentials();

      /// <summary>
      /// Submits the typed username (Enter): blank input is <see cref="CredentialEntryStep.Ignored"/>.
      /// See <see cref="ValidateCredentials"/>.
      /// </summary>
      public CredentialEntryStep SubmitUsername(string? username)
         => Result || string.IsNullOrWhiteSpace(username)
            ? CredentialEntryStep.Ignored
            : _step(ValidateCredentials(username));

      /// <summary>
      /// Submits the typed passkey (Enter): reads <paramref name="input"/> once,
      /// ignores an empty one, and clears the input before validating, so the
      /// secret leaves the control whatever the outcome. See <see cref="ValidateCredentials"/>.
      /// </summary>
      public CredentialEntryStep SubmitPasskey(ISecretInput input)
      {
         ArgumentNullException.ThrowIfNull(input);

         if (Result)
         {
            return CredentialEntryStep.Ignored;
         }

         string passkey = input.Read();
         if (passkey.Length == 0)
         {
            return CredentialEntryStep.Ignored;
         }

         input.Clear();
         return _step(ValidateCredentials(passkey));
      }

      /// <summary>
      /// Accepts the next typed factor. A mismatch poisons until Escape; typed factors are not retained.
      /// Feedback is identical for a right or wrong factor until the last one, which sets
      /// <see cref="Result"/> and raises <see cref="CloseRequested"/> before this returns <c>true</c>.
      /// Completion is final: later calls return <c>false</c>, even after Escape.
      /// </summary>
      public bool ValidateCredentials(string? credential)
      {
         if (Result)
         {
            // The sequence already completed: the dialog is closing or closed.
            return false;
         }

         byte[][]? expected = _expected;
         byte[]? key = _key;
         IsAwaitingPasskeys = true;
         if (expected is null || key is null || _poisoned || credential is null)
         {
            _poisoned |= expected is not null;
            return false;
         }

         int index = _acceptedCount;
         byte[] typed = _digest(key, credential);
         try
         {
            if (index >= expected.Length
               || !CryptographicOperations.FixedTimeEquals(typed, expected[index]))
            {
               _poisoned = true;
               return false;
            }
         }
         finally
         {
            CryptographicOperations.ZeroMemory(typed);
         }

         _acceptedCount++;
         if (_acceptedCount < expected.Length)
         {
            return false;
         }

         Result = true;
         CloseRequested?.Invoke(this, EventArgs.Empty);
         return true;
      }

      private string _title()
         => IsNew ? Strings.Title_NewCredentialsConfirmation : Strings.Title_ActualCredentialsConfirmation;

      private static CredentialEntryStep _step(bool completed)
         => completed ? CredentialEntryStep.Completed : CredentialEntryStep.Next;

      private static byte[] _digest(byte[] key, string value)
      {
         int length = Encoding.UTF8.GetByteCount(value);
         byte[] buffer = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
         try
         {
            int written = Encoding.UTF8.GetBytes(value, buffer);
            return HMACSHA256.HashData(key, buffer.AsSpan(0, written));
         }
         finally
         {
            CryptographicOperations.ZeroMemory(buffer);
            ArrayPool<byte>.Shared.Return(buffer);
         }
      }
   }
}
