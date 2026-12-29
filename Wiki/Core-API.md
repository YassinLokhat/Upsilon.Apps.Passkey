# Core API

Public contracts live in `Upsilon.Apps.Passkey.Interfaces`. The vault implementation is `Upsilon.Apps.Passkey.Core.Models.Database` plus the `Upsilon.Apps.Passkey.Utils` defaults.

## Factories

```csharp
IDatabase Database.Create(
   ICryptographyCenter cryptographicCenter,
   ISerializationCenter serializationCenter,
   IPasswordFactory passwordFactory,
   IClipboardManager clipboardManager,
   ISecretMemoryProtector secretMemoryProtector,
   string databaseFile,
   string username,
   IEnumerable<string> passkeys);

IDatabase Database.Open(
   ICryptographyCenter cryptographicCenter,
   ISerializationCenter serializationCenter,
   IPasswordFactory passwordFactory,
   IClipboardManager clipboardManager,
   ISecretMemoryProtector secretMemoryProtector,
   string databaseFile,
   string username);
```

* `Create` — the file must **not** already exist (`IOException` if it does). Directories on the path are created. Returns an **already logged-in** database (`User` is set): `Login` then throws, as on any vault already unlocked.
* `Open` — the file must exist. `User` stays `null` until progressive login succeeds with every passkey, **in order**.
* When either one throws, the file and its sibling `.pku.lock` are released.
* Async twins: `CreateAsync`, `OpenAsync`. Prefer them from a UI thread (RSA-4096 keygen plus one PBKDF2 stretch per passkey).

Default implementations in `Upsilon.Apps.Passkey.Utils`: `CryptographyCenter`, `JsonSerializationCenter`, `PasswordFactory`, `SecretMemoryProtector` (AES-GCM via `ProtectedSecret`). The host must still supply an OS-specific `IClipboardManager`. Core references only Interfaces; compose Utils at the host (WPF, tests, or your own app).

## `IDatabase`

| Member | Notes |
| ------ | ----- |
| `DatabaseFile` | Path to the `.pku` |
| `User` | `null` until login completes (except after `Create`) |
| `SessionLeftTime` | Seconds remaining before auto-logout; `null` when logged out |
| `EditHistory` | Undo / redo of the session's edits, never written to the file. `Undo` gives back the value the edit replaced, whether it was saved or not. What is typed in one field is one step, until an edit elsewhere, a save, an undo or a redo; each validated password is a step; adding an account with its passwords is one step. A service or an account that was deleted comes back at its place in the list. Both can replace services and accounts with new instances: look items up by `ItemId` afterwards. |
| `Activities` / `CoreAlerts` | Current audit trail and computed alerts |
| `SecretMemoryProtector` | Injected at Create/Open; wraps account passwords, passkeys, and the RSA private key as `IProtectedSecret` |
| `Login` / `LoginAsync` | Append one stretched passkey. Returns `IUser` only on the last correct key: until then nobody is logged in, `User` is `null` (in the `AutoSaveDetected` and `DatabaseSaved` handlers that a login calls too) and nothing can be saved. **No rollback.** After a login that threw, close the vault and open it again, unless the login was only refused: the vault was already unlocked, or another login was running. An `autosave` entry the session cannot read (other passkeys, damage, or a form this version does not read) is deleted, after a reviewable `AutoSaveDiscarded` activity is written, instead of raising `AutoSaveDetected`. |
| `Save` / `SaveAsync` | Persist the logged-in user: the `database` is written and the `autosave` entry removed in one atomic replace. Throws `NullValueException` if not logged in. A Save that fails before that replace (for example with an `IOException`, or with a `VaultFullException` when the vault would exceed 64 MiB: see [[Vault Format]]) keeps the session's keys and unsaved changes. An edit made on another thread during a Save is either saved or still unsaved. The activity log is written again after the replace: when the disk refuses only that write, Save succeeds and the entries stay pending; it throws when another program has just replaced the file (`ExternalVaultReplacedException`) or when its archive no longer opens (`InvalidDataException`, `CorruptedSourceException`). |
| `Delete` | Delete the vault file and end the session. Requires login. Waits for a `Save` running on another thread. When the file cannot be deleted, it throws and the session stays open, with its unsaved changes. So it does when another program has put its own file there (`ExternalVaultReplacedException`): that one is left alone. |
| `Close` / `Dispose` | End the session. Unsaved work remains in the `autosave` ZIP entry. When the last write fails, the vault is closed all the same: `DatabaseClosed` tells why (`LogoutEventArgs.Failure`), then `Close` throws it. Waits for a `Save` or another `Close` running on another thread; a failure of that other `Close` is thrown there only. A `Save` that starts later throws `NullValueException`. Does not wait for a `Login`, which then throws or returns `null`; the `autosave` entry stays for the next one. |
| `HasChanged(itemId)` / `HasChanged(itemId, fieldName)` | Dirty tracking for UI |
| `ImportFromFile` / `ExportToFile` (+ Async) | `.json` or `.csv` only — returns `ImportExportError` (see [[Import Export]]) |
| `RefreshAlerts` | Re-run the Core alert scan without saving (e.g. after host posture changes) |
| `FlushPendingChanges` | Write debounced autosave and activity entries now, without saving the user or sealing the log (e.g. before the OS may kill a backgrounded app). Returns once they are in the file, even when a deferred write had already started; throws when they cannot be written. Does not wait for a `Save` running on another thread. |

Events: `AutoSaveDetected`, `DatabaseSaved`, per-kind Core alert events (`CoreAlertsChanged` (filter on `AlertsChangedEventArgs.Kind`) / `CoreAlertsScanCompleted`), `DatabaseClosed` (`LogoutEventArgs.LoginTimeoutReached` tells you whether idle timeout closed the session, and `LogoutEventArgs.Failure` what made the last write fail, if it did: the unsaved changes, or the last entries of the activity log, may then be missing from the file. After an auto-logout, only this event tells it).

### Async rules

These operations share the progressive passkey stack and the database file. They are not meant to overlap: **await one before starting the next**.

Events are raised from the **worker thread**. A handler that touches UI state must marshal back to its own thread. See [[Usage Cookbook]].

`IPasswordFactory.GeneratePasswordAsync` and `PasswordLeakedAsync` are genuinely asynchronous (they await leak-check providers) rather than merely offloaded.

## Progressive login

Each `Login` call appends the passkey to the in-memory onion stack and attempts decryption. A mistyped value is **never undone**. Further `Login` calls keep stacking on top of it, so even the correct remaining passkeys fail until you `Close()` and `Open` again.

That is intentional online anti-brute-force friction on top of PBKDF2 — not a UX bug. Details: [[Security]].

`Login` returns `null` for an incomplete onion or a wrong passkey (both caught internally). It throws `CorruptedSourceException` when the database entry is corrupted or not a Passkey vault payload, and `InvalidOperationException` when the vault is already unlocked or another `Login` is running: that passkey is not added, and the session, or the other login, goes on.

## `IUser`, `IService`, `IAccount`

```csharp
user.Settings.LogoutTimeout = 15;             // minutes
user.Settings.CleaningClipboardTimeout = 20;  // seconds
user.Passkeys = ["pk1", "pk2"];               // changing passkeys rewrites the onion on Save

IService mail = user.AddService("Proton");
IAccount account = mail.AddAccount(
   "personal",
   [new Identifier(IdentifierType.Email, "me@pm.me")],
   generated);
account.Notes = "2FA on hardware key";
account.PasswordUpdateReminderDelay = 6; // months; 0 = never
account.Options = AccountOption.WarnIfPasswordLeaked
   | AccountOption.WarnIfDuplicatedPassword
   | AccountOption.WarnIfWeakPassword;
```

`IAccount.Passwords` is dated history. Length is capped by `ISettings.NumberOfOldPasswordToKeep`. `IAccount.Identifiers` are **typed** (`IIdentifier`: `IdentifierType` + `Value`) — username, email, phone, passkey label, or authenticator-app label — not bare strings.

```csharp
public enum IdentifierType { Username, Email, PhoneNumber, Passkey, AuthenticatorApp }
public interface IIdentifier { IdentifierType Type { get; } string Value { get; } }
public sealed class Identifier : IIdentifier { /* Type, Value */ }

IEnumerable<IIdentifier> Identifiers { get; set; }
IAccount AddAccount(string label, IEnumerable<IIdentifier> identifiers, string password);
```

`AddAccount` has overloads that omit the label, the password, or both (password can be generated later). Every service and account gets a new random `ItemId`, so two made alike stay distinct.

## `ISettings`

| Property | Unit | Role |
| -------- | ---- | ---- |
| `LogoutTimeout` | minutes | Inactivity auto-logout |
| `CleaningClipboardTimeout` | seconds | Clipboard auto-clear |
| `ShowPasswordDelay` | milliseconds | QR window auto-close (`0` = until dismissed). Named historically for password reveal; the WPF client uses it for QR display. |
| `NumberOfOldPasswordToKeep` | count | Password history cap |
| `NumberOfMonthActivitiesToKeep` | months | Activity retention |
| `AlertsToNotify` | `AlertKindList` (kind ids) | Which alerts to surface — [[Alerts and Activity]] |
| `Language` | IETF tag / `System` or empty | UI language of this vault. `System` follows the OS UI language. Empty = the client's default (in WPF, `System`: the OS UI language, English when it is not shipped). |
| `Theme` | `System` / `Light` / `Dark` or empty | UI theme of this vault. Empty = the client's default (in WPF, `System`: Windows light/dark). |
| `Accent` | `Mint` / `Sky` / `Blue` / `Violet` / `Pink` / `Lime` or empty | UI accent color of this vault. Empty = the client's default (in WPF, `Mint`). |

Each numeric setting accepts `0` up to its `Max*` constant on `ISettings` (`MaxLogoutTimeout` 1 440, `MaxCleaningClipboardTimeout` 3 600, `MaxShowPasswordDelay` 3 600 000, `MaxNumberOfOldPasswordToKeep` 1 000, `MaxNumberOfMonthActivitiesToKeep` 1 200), and `IAccount.PasswordUpdateReminderDelay` up to `IAccount.MaxPasswordUpdateReminderDelay` (1 200). The setters throw `ArgumentOutOfRangeException` outside that range. A value out of range in a vault or an autosave (written by another build, or by hand) is brought back within it at login; the next `Save()` writes it.

Any mutation that is not yet `Save()`d is kept in the `autosave` ZIP entry.

## Crypto, passwords, clipboard

### `ICryptographyCenter`

Fast hash, slow hash (PBKDF2), onion encrypt/decrypt, RSA-4096 PEM keygen, hybrid asymmetric encrypt, sign (`RSA-PSS`) / verify. `EnsureSufficientSlowHashParameters` is the KDF floor used on Open.

### `IPasswordFactory`

CSPRNG over `UpperAlphabetic`, `LowerAlphabetic`, `Numeric`, and `SpecialChars`. `HasLocalFilter` reports whether an offline Bloom filter is attached. When `checkIfLeaked` is true, generation retries at most **five** candidates against the leak corpora and then gives up (returns empty) rather than hammering the remote service.

Leak detection order: Have I Been Pwned range API first (`api.pwnedpasswords.com` — first 5 characters of NTLM with `?mode=ntlm`), then XposedOrNot (`passwords.xposedornot.com` — first 10 characters of raw Keccak-512, not NIST SHA-3), then an optional machine-local HIBP Bloom filter (`.pkbf`) when enabled and present. The password itself never leaves the device for the remote calls. If HIBP answers definitively, XON and Bloom are not contacted. If both remotes are unreachable and a Bloom filter is attached: a **miss** is definitive "not leaked"; a **hit** is treated as leaked (false positives at the build-time quality target; default Balanced ~1 %). If no filter is attached, the check **fails open** (reports "not leaked"). Failed remote checks are not cached; only successful answers are kept in process (never persisted). `PasswordLeakedOffline` consults the Bloom filter only and never touches the network: `true` on a possible hit, `false` on a miss, `null` when no filter is attached (the default interface implementation returns `null`). Core uses it for the master passkeys and for account passwords equal to a passkey.

Hosts wire the filter through `LeakFilterConfig` (`Enabled` / `AutoUpdateFrequency` in days / `FalsePositiveRate` / `FilterPath`). The WPF host sets `FilterPath` in code to `<exe>/pwned-ntlm.pkbf`, or `%LocalAppData%\Passkey\pwned-ntlm.pkbf` when the program's folder is not writable (not persisted in `config.json`) and exposes enable, quality, and frequency via `LocalLeakDatabaseEnabled` / `LocalLeakDatabaseQuality` (`Balanced` / `Strict` / `Paranoid`) / `LocalLeakDatabaseAutoUpdateFrequency`. Quality maps to `FalsePositiveRate` and is applied only on full build or rebuild; `HibpBloomBuildMode.Update` keeps on-disk sizing and never scratch-rebuilds (corrupt `.pkbf` → `HibpBloomCorruptException`; missing file → `FileNotFoundException`). Attach with `PasswordFactory` / `ReloadLocalFilter`. Build and update via `HibpBloomBuilder.RunAsync` (`Utils/LeakFilter/`; incremental updates use concurrent `If-None-Match` revalidation). The WPF host may call incremental update at startup when offline use is enabled, frequency is non-zero, the `.pkbf` and `.ranges` sidecar exist, and `BuiltUtc` is older than the configured number of days — never a first full build; corruption is logged and skipped. See [[Security]] and [[WPF Client]].

### `IClipboardManager`

`SetText(text, autoClearAfter)` clears later **only if** the clipboard still holds that same text. The `int` overload is seconds (`0` or negative means no auto-clear). `RemoveAllOccurrenceAsync` scrubs clipboard history (WinRT APIs are async; do not block a UI or timer thread waiting on it).

## Exceptions hosts should expect

| Exception | When |
| --------- | ---- |
| `IOException` | `Create` when the `.pku` already exists; a write the disk refuses |
| `VaultFullException` (an `IOException`) | A write that would take the vault over its size limit: nothing is written. Keeping fewer months of activities (`ISettings.NumberOfMonthActivitiesToKeep`; `0`, the default, keeps them all), then `Save`, makes room. Activities still to review are always kept |
| `ExternalVaultReplacedException` (an `IOException`) | `Save`, `FlushPendingChanges`, `Delete` or `Close` when another program has changed or replaced the vault file: theirs is left alone. Also a write to a file that is gone; `Delete` then has nothing left to do |
| `WrongPasswordException` | Wrong onion (often swallowed by `Login`, which returns `null`) |
| `CorruptedSourceException` | Payload is not a Passkey vault, its archive or an entry is damaged or missing, or AEAD failed as corruption |
| `InsufficientKdfParametersException` | Header below the KDF floor |
| `NullValueException` | `Save` / `Delete` / import without a logged-in user (and some deserialize paths) |
| `FileNotFoundException` | `HibpBloomBuildMode.Update` when the `.pkbf` is missing (use Build / Rebuild) |
| `HibpBloomCorruptException` | `HibpBloomBuildMode.Update` when the `.pkbf` fails format checks (no scratch rebuild; use Rebuild) |
