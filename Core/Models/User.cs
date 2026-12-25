using System.ComponentModel;
using System.Text.Json.Serialization;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// Logged-in vault owner: services, settings, passkeys, RSA private key, and
   /// the inactivity timer. Item id is prefixed <c>U</c>.
   /// </summary>
   internal sealed class User : IUser, IDisposable
   {
      #region IUser interface explicit Internal

      string IItem.ItemId => Host.Touch(ItemId);

      IDatabase IItem.Database => Host.AsDatabase;

      IEnumerable<IService> IUser.Services
      {
         get => Host.Touch(Services);
         set => Host.AutoSave.UpdateValue(ItemId,
            fieldName: nameof(Services),
            needsReview: false,
            oldValue: Services,
            newValue: _toServiceList(value),
            readableValue: $"({string.Join(", ", value.Select(x => x.ServiceName))})",
            apply: x => Services = x);
      }

      string IUser.Username
      {
         get => Host.Touch(Username);
         set
         {
            _writeCredential(Username != value, () => Host.AutoSave.UpdateValue(ItemId,
               fieldName: nameof(Username),
               needsReview: true,
               oldValue: Username,
               newValue: value,
               readableValue: value,
               apply: x => Username = x));
         }
      }

      IEnumerable<string> IUser.Passkeys
      {
         get => Host.Touch<IEnumerable<string>>([.. Passkeys.Select(x => x.Reveal())]);
         set
         {
            IEnumerable<IProtectedSecret> newPasskeys = [.. value.Select(Host.SecretMemoryProtector.Protect)];

            _writeCredential(Host.SerializationCenter.AreDifferent(Passkeys, newPasskeys), () => Host.AutoSave.UpdateValue(ItemId,
               fieldName: nameof(Passkeys),
               needsReview: true,
               oldValue: Passkeys,
               newValue: newPasskeys,
               readableValue: string.Empty,
               apply: x => Passkeys = x));
         }
      }

      ISettings IUser.Settings
      {
         get => Host.Touch(Settings);
         set
         {
            if (value.GetType() != typeof(Settings))
            {
               throw new InvalidCastException("The ISettings object is not a known implementation");
            }

            Settings = Host.Touch((Settings)value);
         }
      }

      IService IUser.AddService(string serviceName)
      {
         Service service = new()
         {
            User = this,
            ItemId = ItemIdFactory.New(ItemIdFactory.ServicePrefix, Host.CryptographyCenter),
            ServiceName = serviceName
         };

         Host.AutoSave.AddValue(ItemId, readableValue: service.ToString(), needsReview: false, value: service, apply: x => Services.Add(x));

         return service;
      }

      void IUser.DeleteService(IService service)
      {
         Service serviceToRemove = Services.FirstOrDefault(x => x.ItemId == service.ItemId)
            ?? throw new KeyNotFoundException($"The {service} was not found into the {this}'s services list");

         Host.AutoSave.DeleteValue(ItemId, readableValue: serviceToRemove.ToString(), needsReview: true, value: serviceToRemove, apply: x =>
         {
            int position = Services.IndexOf(x);
            _ = Services.Remove(x);
            return position;
         });
      }

      void IUser.RememberClipboardSecret(string text)
         => RememberClipboardSecret(text);

      #endregion

      /// <summary>
      /// Tracks a value that was copied to the clipboard for a later history scrub.
      /// </summary>
      internal void RememberClipboardSecret(string text)
      {
         if (string.IsNullOrEmpty(text))
         {
            return;
         }

         lock (_recentClipboardSecretsGate)
         {
            _ = _recentClipboardSecrets.Add(text);
         }
      }

      internal IUserHost Host
      {
         get => field ?? throw new NullValueException(nameof(Host));
         set
         {
            field = value;

            Settings.User = this;

            foreach (Service service in Services)
            {
               service.User = this;
            }

            _timer.Start();
         }
      }

      public IProtectedSecret PrivateKey { get; set; } = PlaintextSecret.Wrap(string.Empty);

      // Sealed activity-log count at last save (trusted anchor; not AutoSave-tracked).
      // Fewer sealed entries later means the log was rolled back or stripped.
      public int ActivitySealWatermark { get; set; }

      public string ItemId { get; set; } = string.Empty;
      public List<Service> Services { get; set; } = [];

      public string Username { get; set; } = string.Empty;

      public IEnumerable<IProtectedSecret> Passkeys { get; set; } = [];

      // Credential changes are counted, never persisted. A save that derived
      // its keys from earlier credentials must not seal the vault with them,
      // and a change made while a save runs must stay pending: the flag is
      // derived from the count, so that save cannot clear it.
      private int _credentialVersion;
      private int _savedCredentialVersion;
      private int _credentialWrites;

      // True while the username or the passkeys differ from those the vault
      // file is sealed with.
      [JsonIgnore]
      public bool CredentialChanged => CredentialVersion != Volatile.Read(ref _savedCredentialVersion);

      internal int CredentialVersion => Volatile.Read(ref _credentialVersion);

      // True while a credential change is being stored: the user a save writes
      // may already hold the new value, not the one its keys come from.
      internal bool CredentialWriteInProgress => Volatile.Read(ref _credentialWrites) != 0;

      // The vault file is now sealed with the credentials of that version.
      internal void MarkCredentialSaved(int credentialVersion)
         => Volatile.Write(ref _savedCredentialVersion, credentialVersion);

      public Settings Settings { get; set; } = new();

      // Started once the user joins its vault: a running timer keeps its user in
      // memory, so one that is only read from the file must not have any.
      private readonly System.Timers.Timer _timer = new()
      {
         AutoReset = true,
         Interval = 1000,
      };

      public int SessionLeftTime { get; set; }

      // Wall-clock deadlines so background freeze (Android) or sleep still expires
      // the session when the process resumes and the next tick runs.
      private DateTime? _sessionDeadlineUtc;
      private DateTime? _clipboardDeadlineUtc;

      // The timer fires on a ThreadPool thread, so a tick can run concurrently
      // with a Close from the host (logout, Delete). This gate serializes both: a
      // tick already in progress completes before StopTimer disposes the timer,
      // and a late tick that wins the race observes _timerStopped and bails out
      // before touching the now-disposed vault. The tick that ends the session
      // leaves this gate before it closes the vault: a close may have to wait for
      // a save, and takes this gate after its own.
      private readonly System.Threading.Lock _timerGate = new();
      private bool _timerStopped;

      // Clipboard history scrub is async (WinRT). Overlapping ticks must not start
      // a second scrub while one is still enumerating history.
      private int _clipboardScrubRunning;

      private readonly HashSet<string> _recentClipboardSecrets = [];
      private readonly Lock _recentClipboardSecretsGate = new();

      public User()
      {
         _timer.Elapsed += _timer_Elapsed;
      }

      private void _timer_Elapsed(object? sender, System.Timers.ElapsedEventArgs e)
      {
         string[]? clipboardScrubList = null;
         IClipboardManager? clipboardManager = null;
         bool isTimedOut = false;

         lock (_timerGate)
         {
            if (_timerStopped)
            {
               return;
            }

            DateTime utcNow = DateTime.UtcNow;

            if (Settings.LogoutTimeout > 0
               && _sessionDeadlineUtc is { } sessionDeadline)
            {
               int left = (int)Math.Ceiling((sessionDeadline - utcNow).TotalSeconds);
               SessionLeftTime = Math.Max(0, left);

               if (utcNow >= sessionDeadline)
               {
                  Host.AddActivity(itemId: ItemId,
                     Username,
                     serviceName: null,
                     accountName: null,
                     fieldName: null,
                     fieldValue: null,
                     parentName: null,
                     eventType: ActivityEventType.LoginSessionTimeoutReached,
                     needsReview: true);

                  // The last tick: the ones that come while it closes the vault,
                  // below, do nothing.
                  StopTimer();
                  isTimedOut = true;
               }
            }

            if (!isTimedOut
               && Settings.CleaningClipboardTimeout > 0
               && _clipboardDeadlineUtc is { } clipboardDeadline
               && utcNow >= clipboardDeadline)
            {
               lock (_recentClipboardSecretsGate)
               {
                  clipboardScrubList = [.. _recentClipboardSecrets];
                  _recentClipboardSecrets.Clear();
               }

               clipboardManager = Host.ClipboardManager;
               _clipboardDeadlineUtc = utcNow.AddSeconds(Settings.CleaningClipboardTimeout);
            }
         }

         if (isTimedOut)
         {
            // System.Timers.Timer swallows exceptions from Elapsed: trace
            // a failed auto-logout instead of losing it silently.
            try
            {
               Host.CloseOnSessionTimeout();
            }
            catch (Exception ex) when (_traceSessionTimeoutFailure(ex))
            {
               // Unreachable: the filter only traces and returns false.
            }
         }

         if (clipboardScrubList is { Length: > 0 } && clipboardManager is not null)
         {
            _ = _scrubClipboardHistoryAsync(clipboardManager, clipboardScrubList);
         }
      }

      private static bool _traceSessionTimeoutFailure(Exception ex)
      {
         System.Diagnostics.Trace.TraceError($"Session timeout close failed: {ex}");
         return false;
      }

      private async Task _scrubClipboardHistoryAsync(IClipboardManager clipboardManager, IEnumerable<string> removeList)
      {
         if (Interlocked.CompareExchange(ref _clipboardScrubRunning, 1, 0) != 0)
         {
            return;
         }

         try
         {
            _ = await clipboardManager.RemoveAllOccurrenceAsync(removeList).ConfigureAwait(false);
         }
         catch (OperationCanceledException ex)
         {
            System.Diagnostics.Trace.TraceWarning($"Clipboard history scrub failed: {ex}");
         }
         finally
         {
            _ = Interlocked.Exchange(ref _clipboardScrubRunning, 0);
         }
      }

      /// <summary>
      /// Restarts the inactivity and clipboard-clean countdowns from the current
      /// settings. Called on login and on every vault field read via
      /// <see cref="IUserHost.Touch{T}"/>.
      /// </summary>
      public void ResetTimer()
      {
         DateTime utcNow = DateTime.UtcNow;
         // Bounded again here: this runs on every vault read, and a value out of
         // range would overflow the countdown or throw on each of them.
         TimeSpan logout = TimeSpan.FromMinutes(Math.Clamp(Settings.LogoutTimeout, 0, ISettings.MaxLogoutTimeout));
         int clipboardSeconds = Math.Clamp(Settings.CleaningClipboardTimeout, 0, ISettings.MaxCleaningClipboardTimeout);
         SessionLeftTime = (int)logout.TotalSeconds;
         _sessionDeadlineUtc = logout > TimeSpan.Zero
            ? utcNow + logout
            : null;
         _clipboardDeadlineUtc = clipboardSeconds > 0
            ? utcNow.AddSeconds(clipboardSeconds)
            : null;
      }

      /// <summary>
      /// Brings the numeric settings and every account's reminder delay back
      /// within their bounds (see <see cref="Settings.Normalize"/>). Values
      /// changed here are written at the next Save.
      /// </summary>
      internal void NormalizeSettings()
      {
         Settings.Normalize();

         foreach (Account account in Services.SelectMany(static x => x.Accounts))
         {
            account.PasswordUpdateReminderDelay = Math.Clamp(account.PasswordUpdateReminderDelay, 0, IAccount.MaxPasswordUpdateReminderDelay);
         }
      }

      /// <summary>
      /// Gives every service and every account an id of its own (see
      /// <see cref="ItemIdFactory.MakeUnique"/>): a vault written before ids
      /// were random can hold items made alike that share one. Accounts are
      /// checked across the whole vault, where replay looks them up. Ids
      /// changed here are written at the next Save.
      /// </summary>
      internal void EnsureUniqueItemIds()
      {
         ItemIdFactory.MakeUnique(Services,
            ItemIdFactory.ServicePrefix,
            static (service, itemId) => service.ItemId = itemId,
            Host.CryptographyCenter);
         ItemIdFactory.MakeUnique(Services.SelectMany(static x => x.Accounts),
            ItemIdFactory.AccountPrefix,
            static (account, itemId) => account.ItemId = itemId,
            Host.CryptographyCenter);
      }

      // Stores a credential change, counted before and after the value is
      // stored. A save that read the credentials before the value was stored,
      // or that commits while it is being stored, fails its commit check: no
      // save marks a change as saved without sealing the vault with its keys.
      private void _writeCredential(bool changed, Action write)
      {
         if (!changed)
         {
            write();
            return;
         }

         _ = Interlocked.Increment(ref _credentialWrites);
         _ = Interlocked.Increment(ref _credentialVersion);

         try
         {
            write();
         }
         finally
         {
            _ = Interlocked.Increment(ref _credentialVersion);
            _ = Interlocked.Decrement(ref _credentialWrites);
         }
      }

      internal void StopTimer()
      {
         lock (_timerGate)
         {
            if (!_timerStopped)
            {
               _timerStopped = true;
               _timer.Stop();
               _timer.Elapsed -= _timer_Elapsed;
               _timer.Dispose();
            }
         }

         lock (_recentClipboardSecretsGate)
         {
            _recentClipboardSecrets.Clear();
         }
      }

      /// <summary>
      /// Replays an autosave change. The first character of <see cref="Change.ItemId"/>
      /// is the type prefix: <c>U</c> user, <c>S</c> service, <c>A</c> account.
      /// </summary>
      internal void Apply(Change change)
      {
         switch (change.ItemId[0])
         {
            case 'U':
               _apply(change);
               break;
            case 'S':
               Service service = Services.FirstOrDefault(x => change.ItemId == x.ItemId)
                  ?? throw new KeyNotFoundException($"The Service '{change.ItemId}' was not found into the {this}'s services list");

               service.Apply(change);
               break;
            case 'A':
               Account account = Services.SelectMany(x => x.Accounts).FirstOrDefault(x => change.ItemId == x.ItemId)
                  ?? throw new KeyNotFoundException($"The Account {change.ItemId}' was not found into the {this}'s accounts list");

               account.Apply(change);
               break;
            default:
               throw new InvalidDataException("ItemId not valid");
         }
      }

      private void _apply(Change change)
      {
         switch (change.ActionType)
         {
            case ActivityEventType.ItemUpdated:
               switch (change.FieldName)
               {
                  case nameof(Username):
                     _writeCredential(changed: true, () => Username = change.NewValue.DeserializeTo<string>(Host.SerializationCenter));
                     break;
                  case nameof(Passkeys):
                     _writeCredential(changed: true, () => Passkeys = change.NewValue.DeserializeTo<IEnumerable<IProtectedSecret>>(Host.SerializationCenter));
                     break;
                  case nameof(Services):
                     Services = change.NewValue.DeserializeTo<List<Service>>(Host.SerializationCenter);
                     foreach (Service service in Services)
                     {
                        service.User = this;
                     }
                     break;
                  default:
                     if (!Settings.TryApplyChange(change.FieldName, change.NewValue, Host.SerializationCenter))
                     {
                        throw new InvalidDataException("FieldName not valid");
                     }
                     break;
               }
               break;
            case ActivityEventType.ItemAdded:
               Service serviceToAdd = change.NewValue.DeserializeTo<Service>(Host.SerializationCenter);
               serviceToAdd.User = this;
               Services.Insert(change.PositionIn(Services.Count), serviceToAdd);
               break;
            case ActivityEventType.ItemDeleted:
               Service serviceToDelete = change.NewValue.DeserializeTo<Service>(Host.SerializationCenter);
               _ = Services.RemoveAll(x => x.ItemId == serviceToDelete.ItemId);
               break;
            default:
               throw new InvalidEnumArgumentException(nameof(change.ActionType), (int)change.ActionType, typeof(ActivityEventType));
         }
      }

      public override string ToString() => Host.Username;

      public bool HasChanged() => Host.HasPendingChanges(ItemId) || Services.Any(x => x.HasChanged());

      public void Dispose() => _timer?.Dispose();

      private static List<Service> _toServiceList(IEnumerable<IService> services)
         => [.. services.Where(x => x is Service).Select(x => (Service)x)];
   }
}
