# Architecture

Upsilon.Apps.Passkey is four layers and three solution files. The only **OS-specific** dependency Core asks of its host is `IClipboardManager`. In-memory secret wrapping is injected as `ISecretMemoryProtector` (Utils ships a default). File I/O lives in Core (BCL). HTTP leak checks (on by default, turned off per account) and the optional offline HIBP Bloom filter live in Utils (`PasswordFactory`, `Utils/LeakFilter/`). Those are not injected ports. **Core references Interfaces only** — it never takes a ProjectReference to Utils; the host (WPF, tests, or your app) composes the defaults.

## Repository layout

| Path | Role |
| ---- | ---- |
| `Interfaces/` | Public contracts (`IDatabase`, `IUser`, `IIdentifier` / `Identifier`, crypto, serialization, clipboard, `IProtectedSecret`, `ISecretMemoryProtector`, `PlaintextSecret`). |
| `Utils/` | Default implementations: `CryptographyCenter`, `JsonSerializationCenter`, `PasswordFactory`, `SecretMemoryProtector` / `ProtectedSecret`, and `LeakFilter/` (`.pkbf` Bloom file, builder, config). **Zero NuGet packages** (BCL only). |
| `Core/` | Vault implementation: onion encryption, `.pku` I/O, alerts, import/export. **Zero NuGet packages** (BCL only). Depends on Interfaces only. Vault-internal helpers stay under `Core/Utils/` (`QrCode`, file lock, activity, import/export). |
| `GUI/Presentation/` | Shared ports / ViewModels (`net10.0`, zero NuGet) host-agnostic. Its `ClipboardService` is the clients' `IClipboardManager`, over the host's `IClipboardPlatform`. `Vaults/` keeps a vault in a folder the user picked, over the host's `IVaultFolders`, where files have no path. |
| `GUI/WPF/` | Windows desktop client (MVVM + a small `AppServices` locator). Composes Utils defaults and supplies the Windows clipboard (`IClipboardPlatform`). |
| `GUI/MAUI/` | .NET MAUI client for Windows and Android, in progress and not released (one trial page for now: themes, languages, shared controls, dialogs). Shares `GUI/Presentation` with WPF. |
| `UnitTests/Multiplateform/` | OS-independent Core/Utils tests (`net10.0`). |
| `UnitTests/Presentation/` | Presentation ports, services and shared ViewModels (`net10.0`). |
| `UnitTests/Windows/` | WPF host tests: theme, `{loc:Loc}` extension, language delivery to open windows, keyboard focus and held keys (`net10.0-windows`; references WPF + Multiplateform). |

| Solution | Projects |
| -------- | -------- |
| `Upsilon.Apps.Passkey.Windows.slnx` | Interfaces, Utils, Core, Presentation, WPF GUI, tests |
| `Upsilon.Apps.Passkey.Linux.slnx` | Interfaces, Utils, Core, Presentation, Multiplateform + Presentation tests |
| `Upsilon.Apps.Passkey.MAUI.slnx` | Interfaces, Utils, Core, Presentation, MAUI host (needs the MAUI workloads) |

The WPF app gives Core the shared `ClipboardService` (over its own `IClipboardPlatform`) as `IClipboardManager`, and `ISecretMemoryProtector`; it hosts dialogs, session, and navigation behind `AppServices` so ViewModels stay unit-testable without a window.

## Domain graph

```mermaid
flowchart LR
  IUser --> IItem
  IService --> IItem
  IAccount --> IItem
  IItem --> IDatabase
  IDatabase --> IUser
  IDatabase --> IEditHistory
  IUser --> ISettings
  ISettings --> AlertKindList
  IUser --> IService
  IService --> IAccount
  IAccount --> IIdentifier
  IDatabase --> IActivity
  IDatabase --> IAlert
  IDatabase --> ICryptographyCenter
  IDatabase --> ISerializationCenter
  IDatabase --> IPasswordFactory
  IDatabase --> IClipboardManager
  IDatabase --> ISecretMemoryProtector
  ISecretMemoryProtector --> IProtectedSecret
```

`IUser`, `IService`, and `IAccount` implement `IItem` (`ItemId`: unique in the vault and kept for the item's life, random for services and accounts; `HasChanged()`; back-reference to `IDatabase`). Account logins are typed `IIdentifier` values (`IdentifierType` + `Value`), not bare strings. `IDatabase` implements `IDisposable`: `Dispose()` closes the session the same way as `Close()`.

## Class diagram

```mermaid
classDiagram
    direction LR

    namespace Upsilon.Apps.Passkey.Interfaces.Utils {
        class ISerializationCenter {
            <<interface>>
            +Serialize(in toSerialize T) string
            +Deserialize(in toDeserialize string) T
        }

        class IClipboardManager {
            <<interface>>
            +SetText(in text string, in autoClearAfter TimeSpan?) void
            +SetText(in text string, in autoClearAfter int) void
            +RemoveAllOccurrenceAsync(in removeList IEnumerable~string~, in cancellationToken CancellationToken) Task~int~
        }

        class IPasswordFactory {
            <<interface>>
            +bool HasLocalFilter
            +string UpperAlphabetic
            +string LowerAlphabetic
            +string Numeric
            +string SpecialChars
            +GeneratePassword(in length int, in alphabet string, in checkIfLeaked bool) string
            +GeneratePasswordAsync(in length int, in alphabet string, in checkIfLeaked bool, in cancellationToken CancellationToken) Task~string~
            +PasswordLeaked(in password string) bool
            +PasswordLeakedAsync(in password string, in cancellationToken CancellationToken) Task~bool~
        }

        class ISecretMemoryProtector {
            <<interface>>
            +Protect(in secret string?) IProtectedSecret
        }

        class IProtectedSecret {
            <<interface>>
            +Reveal(void) string
        }

        class ICryptographyCenter {
            <<interface>>
            +int HashLength
            +KdfParameters DefaultSlowHashParameters
            +GetHash(in source string) string
            +GetSlowHash(in source string, in parameters KdfParameters) string
            +EnsureSufficientSlowHashParameters(in parameters KdfParameters) void
            +EncryptSymmetrically(in source string, in passwords IEnumerable~string~) string
            +DecryptSymmetrically(in source string, in passwords IEnumerable~string~) string
            +GenerateRandomKeys(out publicKey string, out privateKey string) void
            +EncryptAsymmetrically(in source string, in key string) string
            +DecryptAsymmetrically(in source string, in key string) string
            +GetPublicKey(in privateKey string) string
            +Sign(in source string, in privateKey string) string
            +Verify(in source string, in signature string, in publicKey string) bool
        }

        class KdfParameters {
            +KdfAlgorithm Algorithm
            +int Iterations
            +int OutputLength
            +string Salt
        }
    }

    namespace Upsilon.Apps.Passkey.Interfaces.Models {
        class IItem {
            <<interface>>
            +string ItemId
            +IDatabase Database
            +HasChanged(void) bool
        }

        class IIdentifier {
            <<interface>>
            +IdentifierType Type
            +string Value
        }

        class Identifier {
            +IdentifierType Type
            +string Value
        }

        class IAccount {
            <<interface>>
            +IService Service
            +string Label
            +string Notes
            +IEnumerable~IIdentifier~ Identifiers
            +string Password
            +Dictionary~DateTime_string~ Passwords
            +int PasswordUpdateReminderDelay
            +AccountOption Options
        }

        class IService {
            <<interface>>
            +IUser User
            +string ServiceName
            +Uri? Url
            +string Notes
            +IEnumerable~IAccount~ Accounts
            +AddAccount(in label string, in identifiers IEnumerable~IIdentifier~, in password string) IAccount
            +AddAccount(in label string, in identifiers IEnumerable~IIdentifier~) IAccount
            +AddAccount(in identifiers IEnumerable~IIdentifier~, in password string) IAccount
            +AddAccount(in identifiers IEnumerable~IIdentifier~) IAccount
            +DeleteAccount(in account IAccount) void
        }

        class IUser {
            <<interface>>
            +string Username
            +IEnumerable~string~ Passkeys
            +ISettings Settings
            +IEnumerable~IService~ Services
            +AddService(in serviceName string) IService
            +DeleteService(in service IService) void
            +RememberClipboardSecret(in text string) void
        }

        class ISettings {
            <<interface>>
            +int LogoutTimeout
            +int CleaningClipboardTimeout
            +int ShowPasswordDelay
            +int NumberOfOldPasswordToKeep
            +int NumberOfMonthActivitiesToKeep
            +AlertKindList AlertsToNotify
            +FollowAppCode string$
            +string Language
            +string Theme
            +string Accent
        }

        class IEditHistory {
            <<interface>>
            +bool CanUndo
            +bool CanRedo
            +Undo(void) void
            +Redo(void) void
            +Clear(void) void
            +EventHandler? HistoryChanged
        }

        class IDatabase {
            <<interface>>
            +string DatabaseFile
            +IUser? User
            +IEditHistory EditHistory
            +int? SessionLeftTime
            +IEnumerable~IActivity~? Activities
            +IReadOnlyDictionary~string, IReadOnlyList~IAlert~~ CoreAlerts
            +ISerializationCenter SerializationCenter
            +ICryptographyCenter CryptographyCenter
            +IPasswordFactory PasswordFactory
            +IClipboardManager ClipboardManager
            +ISecretMemoryProtector SecretMemoryProtector
            +EventHandler~AlertsChangedEventArgs~? CoreAlertsChanged
            +EventHandler? CoreAlertsScanCompleted
            +EventHandler~AutoSaveDetectedEventArgs~? AutoSaveDetected
            +EventHandler? DatabaseSaved
            +EventHandler~LogoutEventArgs~? DatabaseClosed
            +Login(in passkey string) IUser?
            +LoginAsync(in passkey string, in cancellationToken CancellationToken) Task~IUser?~
            +Save(void) void
            +SaveAsync(in cancellationToken CancellationToken) Task
            +RefreshAlerts(void) void
            +FlushPendingChanges(void) void
            +Delete(void) void
            +Close(void) void
            +HasChanged(in itemId string) bool
            +HasChanged(in itemId string, in fieldName string) bool
            +ImportFromFile(in filePath string) ImportExportError
            +ImportFromFileAsync(in filePath string, in cancellationToken CancellationToken) Task~ImportExportError~
            +ExportToFile(in filePath string) ImportExportError
            +ExportToFileAsync(in filePath string, in cancellationToken CancellationToken) Task~ImportExportError~
        }

        class IActivity {
            <<interface>>
            +DateTime DateTime
            +string ItemId
            +string? Username
            +string? ServiceName
            +string? AccountName
            +string? FieldName
            +string? FieldValue
            +string? ParentName
            +ActivityEventType EventType
            +bool NeedsReview
        }

        class IAlert {
            <<interface>>
            +string Source
            +string Kind
            +AlertSeverity Severity
        }
    }

    IUser --|> IItem
    IService --|> IItem
    IAccount --|> IItem
    Identifier ..|> IIdentifier
    IDatabase ..|> IDisposable
    IItem --> IDatabase : Database
    IAccount --> IService : Service
    IAccount "0..*" --> "*" IIdentifier : Identifiers
    IService --> IUser : User
    IUser --> ISettings : Settings
    IService "0..*" --> "*" IAccount : Accounts
    IUser "0..*" --> "*" IService : Services
    IDatabase --> IUser : User
    IDatabase --> IEditHistory : EditHistory
    IDatabase "0..*" --> "*" IAlert : CoreAlerts
    IDatabase "0..*" --> "*" IActivity : Activities
    IDatabase --> ISerializationCenter : SerializationCenter
    IDatabase --> ICryptographyCenter : CryptographyCenter
    IDatabase --> IPasswordFactory : PasswordFactory
    IDatabase --> IClipboardManager : ClipboardManager
    IDatabase --> ISecretMemoryProtector : SecretMemoryProtector
    ISecretMemoryProtector ..> IProtectedSecret : Protect
```

Event-arg types (`AlertsChangedEventArgs`, `AutoSaveDetectedEventArgs`, `LogoutEventArgs`) and enums (`IdentifierType`, `AccountOption`, …) live under `Interfaces.Events` / `Interfaces.Enums` — see the fuller diagram in the repository `README.md`.

## Design choices that show up in usage

* **No DI container in WPF.** `AppServices` is a small locator so tests can swap session, dialogs, clipboard, and navigation.
* **Internal host surfaces.** `Database` is a partial class. Narrow internal hosts (`IActivityHost`, `IAutoSaveHost`, `IUserHost`) keep `ActivityCenter`, `AutoSave`, and `User` from digging into `Database` members (CodeQL `cs/coupled-types`). Public API stays on `IDatabase` / `IUser`.
* **Sticky KDF header** in the `.pku`. Reopen always uses the parameters stored in the file. There is no automatic upgrade to `DefaultSlowHashParameters` on save today. That header is the hook for a future work-factor or algorithm migration. See [[Vault Format]].
* **Deferred ZIP writes** (~500 ms debounce) while logged in. Pre-login audit events (open, failed login) still write immediately so the trail survives a crash before the session starts.
* **Core always gets a path.** Its lock, its temporary siblings and its atomic replace need one. Where the user's files have none (Android), `GUI/Presentation/Vaults/` gives Core a private, encrypted working copy, and writes that copy back to the user's folder. The host only implements `IVaultFolders`: eight blocking calls that list, read, create, rename, sync and delete the files of a folder by name. What to write, in what order, and what to do after an interruption is shared code, tested without a device. See [[Vault Format]]. So are the ViewModels around it: the vaults of a folder (`VaultPickerViewModel`), those whose last changes are not in their folder yet (`UnsentVaultsViewModel`), and what the user of an open vault should know of its folder (`FolderNoticeViewModel`).
* **What the user asked for and failed is told**, not only logged: the ViewModel that ran the save, the import, the export or the deletion catches it, since an exception that leaves a command would end an Android app. One that nobody expected is stopped at the command, logged, and told by `UnexpectedErrors`, on the hosts that set `AppServices.Errors`: the MAUI client does, WPF has its own handler. Nobody asked for the last write of a vault at an auto-logout: Core puts its failure in `LogoutEventArgs.Failure`, and the login tells it. See [[WPF Client]].
* **What is shown over a vault ends with it.** `SessionScope` ends when that vault closes, however it does (logout, lock, auto-logout, deletion) and on whatever thread: the exit prompt and the credentials question are given up then, even if the host leaves them on the screen. What was opened at the login has no vault: it ends when the user comes back too late to a hidden app (`AppBackground.ReturnedLate`), except a message, which stays until it is read.
* **The host tells what its screens do, the shared code decides what it means.** Android starts and stops screens, not apps, and replaces one for a mere change of text size. `MainActivity` and `WindowGuard` pass each of these events on; `AppLifecycle` turns them into one departure and one return of the app, and `AppBackground` does the rest: what to close and to write on leaving, whether to lock on the way back. A host that nothing hides has no `AppServices.Lifecycle`: Windows, on both clients.
* **One class ends a dialog, where views do not block.** On WPF, showing a modal window blocks until it closes. On the MAUI host, `DialogRunner` ends a dialog on whichever comes first: its ViewModel is done, the user leaves it, its `SessionScope` ends, or the request is cancelled. It closes the view, then has the ViewModel let go of what it holds (`OnClosed`), even when the view did not close. The host only shows and closes (`IDialogHostView`). Its open dialogs are layers of one modal page (`DialogHost`), not a page each: MAUI only takes away the last page, and not while the app is hidden, so a closed dialog could keep a secret on screen.
* **Zero-dependency Core, Utils, Interfaces, and WPF.** `Directory.Build.targets` fails the build if a third-party `PackageReference` appears (SDK toolchain packages such as `Microsoft.NET.ILLink.Tasks` are allowlisted). Supply-chain surface is the .NET BCL plus CI (CodeQL on GitHub runners). The MAUI host is the one exception: it may only reference the `Microsoft.Maui.*` packages it lists by exact name. See [[Contributing]].
