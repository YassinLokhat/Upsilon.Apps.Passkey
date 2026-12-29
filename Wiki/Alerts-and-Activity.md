# Alerts and Activity

Alerts are published by **independent sources** (Core vault scans, host/GUI posture). Each alert implements a minimal `IAlert` (`Source`, `Kind`, `Severity`). Typed payloads live on kind-specific interfaces (`IActivityReviewAlert`, `IAccountsAlert`, `IVaultSecuritySettingsAlert`, passkey interfaces, `IHostSecuritySettingsAlert`). The GUI client aggregates sources in the shared Presentation `AlertBroker` and filters with `ISettings.AlertsToNotify` (an `AlertKindList` of kind ids).

## Alert kinds (`AlertKinds`)

Severity values are `AlertSeverity` (`Info` / `Warning` / `Critical`).

| Kind | Source | Severity | When it fires |
| ---- | ------ | -------- | ------------- |
| `ActivityReview` | Core | Max over rows: `Critical` (login-failed / tamper / session-timeout / **export**), `Warning` (`ItemUpdated` / `ItemDeleted`, …), `Info` (import / `ItemAdded` / autosave-merge) | Activities with `NeedsReview` |
| `PasswordUpdateReminder` | Core | `Critical` | Current password older than `IAccount.PasswordUpdateReminderDelay` months (`0` = never) |
| `DuplicatedPasswords` | Core | `Warning` | Same secret on ≥2 accounts, and **at least one** has `AccountOption.WarnIfDuplicatedPassword` |
| `PasswordLeaked` | Core (+ `IPasswordFactory`) | `Critical` | Opt-in leak check found the password in a corpus (`AccountOption.WarnIfPasswordLeaked`) |
| `WeakAccountPassword` | Core | `Warning` | Account password fails `SecretQuality`, and the account has `AccountOption.WarnIfWeakPassword` |
| `VaultSecuritySettings` | Core | `Warning` | Protective **vault** settings off — see `SecuritySettingsIssue` below |
| `InsufficientPasskeys` | Core | `Critical` if ≤1 layer; else `Warning` | Fewer than `AlertKinds.RecommendedPasskeyCount` (2) onion passkeys |
| `WeakPasskey` | Core | `Critical` | A passkey fails `SecretQuality` (length / classes / trivial / matches username) |
| `PasskeyLeaked` | Core (+ `IPasswordFactory`) | `Critical` | A passkey is found in the offline leak filter (`.pkbf`); the scan never checks passkeys online |
| `PasskeyReusedAsAccountPassword` | Core | `Critical` | A passkey equals an account password |
| `HostSecuritySettings` | Host (GUI) | `Warning` | App-level posture — see `HostSecurityIssue` |

### Vault security issues (`SecuritySettingsIssue`)

`AutoLogoutDisabled`, `ClipboardCleaningDisabled`, `QrAutoCloseDisabled`, `NoAccountLeakCheck` / `NoAccountDuplicateCheck` / `NoAccountWeakPasswordCheck` / `NoAccountUpdateReminder` (each when **no** account has that opt-in; requires ≥1 account).

### Host security issues (`HostSecurityIssue`)

`IdleLoginDisabled` (login idle timeout `0`), `OfflineLeakFilterUnavailable` (no loaded `.pkbf`).

### Secret quality (`SecretQuality`)

Local heuristics (no network) for `WeakPasskey` / `WeakAccountPassword`:

* minimum length **12**
* at least **3** character classes among lower / upper / digit / special
* not equal to the username (case-insensitive)
* not a trivial run (all identical chars, or strict ascending/descending code points)

Payloads never include the secret plaintext — only indexes / issue flags / related accounts.

## How clients consume alerts

Core raises `CoreAlertsChanged` once per kind with an unfiltered snapshot (`AlertsChangedEventArgs.Kind` / `Alerts`), plus `CoreAlertsScanCompleted`. Prefer `IDatabase.CoreAlerts` for the latest Core map.

Each scan runs in **two phases** so local posture is never blocked on network I/O:

1. **Local phase** — Activity, password-update reminders, duplicates, vault security, passkey quality / reuse, weak account passwords. Commits those kinds and raises `CoreAlertsChanged` + `CoreAlertsScanCompleted` as one unit (no abort between kind events and completion).
2. **Leak phase** — `PasswordLeaked` via `IPasswordFactory.PasswordLeakedAsync`, `PasskeyLeaked` via `IPasswordFactory.PasswordLeakedOffline`. Patches only those kinds (and `Account.PasswordLeaked` flags), then raises the same event pair again.

If a newer `RefreshAlerts` / Save supersedes a scan **before** it starts publishing, that generation is discarded. Once a generation begins publishing a batch, completion is always paired with that batch. Unexpected exceptions in the background scan are traced and still surface a completion when nothing was published yet, so clients are never left waiting indefinitely.

The shared `AlertBroker` (`GUI/Presentation/Alerts`) also publishes host alerts and applies `AlertsToNotify`. It stores per-kind updates on `CoreAlertsChanged` and raises `NotifiedAlertsChanged` on `CoreAlertsScanCompleted` (after refreshing host posture). Menu colors come from `IAlert.Severity` (`AlertSeverity` on the ViewModel, mapped to brushes by `AlertSeverityToBrushConverter`), not hard-coded kinds. When `AlertsToNotify` is empty, the WPF client shows a **MessageBox**.

Duplicate and password-update reminder alerts are local. Account password leak checks use `IPasswordFactory.PasswordLeakedAsync` (HIBP → XposedOrNot → optional local `.pkbf`), fail-open when unreachable. Master passkeys, and any account password equal to one, are checked with `IPasswordFactory.PasswordLeakedOffline` against the local `.pkbf` only: a hash prefix sent online would narrow the passkey search for whoever holds the `.pku`. Without an offline filter no passkey is checked; the host reports the missing filter as `HostSecurityIssue.OfflineLeakFilterUnavailable` in `HostSecuritySettings`. See [[Security]].

## Activity log (`IActivity`)

| Property | Meaning |
| -------- | ------- |
| `DateTime` | When the event was recorded |
| `ItemId` | Related item, or empty for vault-level events |
| `Username` / `ServiceName` / `AccountName` | Scope of the event (user, service, or account) |
| `FieldName` / `FieldValue` | Changed field and new value, or error context (e.g. `ImportExportError` + enum member name). Never contains `ProtectedSecret` plaintext (`ToString()` on secrets is `***`), and **Notes** values are omitted from `FieldValue` the same way as passwords (field name is still audited). |
| `ParentName` | Parent item name for account-level updates |
| `EventType` | `ActivityEventType` |
| `NeedsReview` | Drives `ActivityReview`. Clearing it (the Activities grid checkbox) is written back into the log on the next sealed persist (Save or logout). |

There is no persisted `Message` string. Core stores structured fields in a pipe-delimited wire format (`Activity.ToString()`). The **WPF** Activities grid builds localized text at display time from `EventType` + these fields via `ActivityViewModel` (`Activity_*` / `EnumValue_*` keys — see [[WPF Client]] Localization).

Retention is `ISettings.NumberOfMonthActivitiesToKeep`: `0`, the default, keeps everything, and entries that still need a review are always kept.

### Event kinds

Numeric values are a **persistence contract** and must stay stable. Mapping from `AutoSaveMergeBehavior` is explicit in code — do not rely on matching ordinals.

| Group | Values |
| ----- | ------ |
| Autosave merge | `MergeAndSaveThenRemoveAutoSaveFile`, `MergeWithoutSavingAndKeepAutoSaveFile`, `DontMergeAndRemoveAutoSaveFile`, `DontMergeAndKeepAutoSaveFile` |
| Session | `DatabaseCreated`, `DatabaseOpened`, `DatabaseSaved`, `DatabaseClosed`, `LoginSessionTimeoutReached`, `LoginFailed`, `UserLoggedIn`, `UserLoggedOut` |
| Import / export | `ImportingDataStarted`, `ImportingDataSucceeded`, `ImportingDataFailed`, `ExportingDataStarted`, `ExportingDataSucceeded`, `ExportingDataFailed` |
| Items | `ItemUpdated`, `ItemAdded`, `ItemDeleted` |
| Integrity | `ActivityLogTampered` |
| Autosave recovery | `AutoSaveDiscarded`: at login, an autosave entry the session could not read was deleted |

## How the log is protected

Because entries must be writable **without being logged in**, writing relies on the **public** RSA key alone and therefore cannot be protected by a secret. Integrity is provided by **sealing**, which makes tampering *detectable* on the next login:

* On every save **while a user is logged in**, the whole current log is sealed: an **RSA-PSS-SHA256** signature (user's private key) over a canonical payload of the sealed entry count, the activity log's public key, and the sealed entry ciphertexts. Verification only needs the public key.
* The number of sealed entries is anchored inside the **encrypted, AEAD-protected database** (`ActivitySealWatermark`). That lets the next login detect a **rollback/truncation** of the sealed entries, or a **stripped** signature.
* On login the stored public key must match the key pair in the database (defeats **key substitution**), and the signature must be valid over the sealed entries (defeats **modification, forgery, and reordering** of the sealed portion).
* Entries are encrypted with the public key stored in the log. When it does not match the database's key pair, login puts the vault's own public key back **before writing anything**, even if the login then fails, so the tampering alert and every later entry stay readable by the owner only. Only entries written before the vault is unlocked (such as `DatabaseOpened` or `LoginFailed`) can have been encrypted with a substituted key: whoever holds that key can read them, including the username entered.
* An entry that cannot be read (it does not decrypt with the vault's private key, or its date cannot be read) is **never skipped or dropped**. Until it is reviewed, it shows at each login as an `ActivityLogTampered` row with `NeedsReview` set, dated to that login, in the vault user's name, and its ciphertext is stored unchanged, retention purges included. Clearing `NeedsReview` then stores the reviewed alert in its place.
* If any check fails, login is **not** blocked. A reviewable `ActivityLogTampered` activity is recorded so the user is alerted. A log that cannot be loaded at all (for example one over the resource budgets) makes login fail instead, and is left unsealed. So is the log of a vault closed during a login, or after one that failed: it may not have been checked yet.

Each record itself is hybrid-encrypted: random AES key wrapping the payload, key wrapped with **RSA-OAEP-SHA256**. That is why a failed login can still append a ciphertext the legitimate user can read later.

### Unsealed tail (limitation)

Entries added since the last logged-in save — including events written while no one is logged in, such as failed logins — are **not** protected against deletion or alteration by an attacker with write access to the file. Detecting that fully would require a trusted external log; it is out of scope for a purely local tool. Everything sealed at the last login remains tamper-evident. See [[Threat Model]].

## Concrete usage: review failed logins

```csharp
foreach (IActivity activity in database.Activities ?? [])
{
   if (activity.EventType == ActivityEventType.LoginFailed
      || activity.EventType == ActivityEventType.ActivityLogTampered)
   {
      // Surface in UI; NeedsReview should already feed ActivityReview
   }
}

if (database.CoreAlerts.TryGetValue(AlertKinds.PasswordLeaked, out var leaked)
    && leaked.OfType<IAccountsAlert>().FirstOrDefault() is { } alert)
{
   foreach (IAccount account in alert.Accounts)
   {
      // …
   }
}
```
