# Import and Export

`ImportFromFile` / `ExportToFile` (and their `Async` twins) are routed by **file extension**. Only `.json` and `.csv` are supported; any other extension fails and is recorded on the activity log.

Import requires a logged-in user. Export and import files are **unencrypted plaintext** for interoperability — see [[Security]] known limitations. Prefer copying the encrypted `.pku` for backup. The WPF client confirms credentials when opening User Settings and shows a **plaintext warning** before each export write. Protect or delete export files after use.

## What each format carries

| Format | Settings | Services and accounts | Password history |
| ------ | -------- | --------------------- | ---------------- |
| `.json` | Yes | Yes | Yes (`Passwords` dictionary) |
| `.csv` | No | Yes | No in the file (current password only); import seeds one dated history entry from that password so password-update reminders work immediately |

The `.csv` path uses **JSON-encoded cells**, so commas, quotes, and notes survive. The `Identifiers` cell is pipe-joined **values only** — type is **not** stored in CSV. On import, each value is re-typed with `IdentifierTypeDetector` (phone → `PhoneNumber`, email → `Email`, otherwise `Username`). JSON vault export/import keeps full `{ "Type", "Value" }` objects.

* **Import** accepts **comma-separated** or **tab-separated** rows (delimiters inside quoted or backslash-escaped cells are kept).
* **Export** always writes **tab-separated (TSV)** rows.

## JSON shape

Enums use `JsonStringEnumConverter`. Flags (`Options`) are comma-separated names; `AlertsToNotify` is a kind-id list (`AlertKindList`).

`ItemId` values appear on export. Import gives every item a new random id through `AddService` / `AddAccount`; do not rely on round-tripping ids as a merge key. Import **fails** if a service name already exists in the vault or is blank — there is no merge-by-name.

```json
{
  "Settings": {
    "LogoutTimeout": 9,
    "CleaningClipboardTimeout": 99,
    "ShowPasswordDelay": 999,
    "NumberOfOldPasswordToKeep": 9,
    "NumberOfMonthActivitiesToKeep": 9,
    "AlertsToNotify": ["PasswordUpdateReminder", "DuplicatedPasswords", "PasswordLeaked"]
  },
  "Services": [
    {
      "ServiceName": "GitHub",
      "Url": "https://github.com",
      "Notes": "Work org",
      "Accounts": [
        {
          "Label": "work",
          "Identifiers": [
            { "Type": "Email", "Value": "alice@company.com" },
            { "Type": "Username", "Value": "alice-backup" }
          ],
          "Password": "use-a-real-secret",
          "Passwords": {
            "2025-11-28T14:48:28.6023277+03:00": "use-a-real-secret"
          },
          "Notes": "",
          "PasswordUpdateReminderDelay": 6,
          "Options": "WarnIfPasswordLeaked, WarnIfDuplicatedPassword"
        }
      ]
    }
  ]
}
```

`AccountOption` values: `None`, `WarnIfPasswordLeaked`, `WarnIfDuplicatedPassword` (flags).

`IdentifierType` values (JSON / vault): `Username`, `Email`, `PhoneNumber`, `Passkey`, `AuthenticatorApp`.

## CSV shape

Required headers, in any column order as long as **all names are present**:

`ServiceName`, `ServiceUrl`, `ServiceNotes`, `AccountLabel`, `Identifiers`, `Password`, `AccountNotes`, `AccountOptions`, `PasswordUpdateReminderDelay`

The `Identifiers` cell holds pipe-joined **string values only** (no type field). Example: `"alice@company.com|alice-backup"`. Types are inferred on import as above; `Passkey` / `AuthenticatorApp` cannot be expressed in CSV and become `Username` / `Email` / `PhoneNumber` by detection.

Example (tabs between columns — commas work the same on import; each cell is a JSON string):

```
ServiceName	ServiceUrl	ServiceNotes	AccountLabel	Identifiers	Password	AccountNotes	AccountOptions	PasswordUpdateReminderDelay
"GitHub"	"https://github.com"	"Work org"	"work"	"alice@company.com|alice-backup"	"secret"	""	"WarnIfPasswordLeaked"	6
"GitHub"	"https://github.com"	"Work org"	"personal"	"alice@pm.me"	"other-secret"	"2FA"	"None"	0
```

Two rows with the same `ServiceName` become two accounts on one service, in file order.

## API usage

```csharp
ImportExportError imported = await database.ImportFromFileAsync(@"C:\temp\migration.json");
ImportExportError exported = await database.ExportToFileAsync(@"C:\temp\backup.csv");
```

Both return `ImportExportError.None` on success. Any other value is the failure reason (missing file, destination already exists on export, bad extension, empty data, duplicate service name, malformed cells, and so on). Failures also append `ImportingDataFailed` / `ExportingDataFailed` activities with `FieldName = ImportExportError`, `FieldValue = <enum member name>`, and `NeedsReview = true`. Localization happens in the WPF client — see [[Alerts and Activity]].

### Persistence side effects

* If the vault has unsaved edits, **import and export both call `Save` first** so dirty state is not left only in `autosave`.
* A **successful import also saves** again (imported services/settings are persisted into `database` and the activity trail is flushed). You do not need a separate `Save()` after a successful import. When that save fails, the call throws what `Save` throws, and the imported data stays in the open vault as unsaved changes.
* **Export refuses to overwrite**: if the destination path already exists, export fails with `ImportExportError.ExportFileAlreadyExists` (localized as “export file already exists” inside the activity sentence). Choose a new path or delete the file first.
* **An export that fails can leave a file written in part**, in clear. The WPF client deletes it, and tells the user when it cannot; stopped in the middle of an export, it can do neither. Any other host has to do the same, for `ExportToFile`, which throws what the disk refused (`IOException`, `UnauthorizedAccessException`), and for `ExportToStream`, which returns `ImportFileNotAccessible`.

## Concrete migration from another password manager

1. Export the other tool to CSV or JSON.
2. Reshape columns to the header list above. JSON-encode **each** cell (a raw unquoted field will fail parse). Use commas or tabs between cells.
3. Unlock Passkey. If a service named `GitHub` already exists, rename or delete it first — import is all-or-nothing on that check.
4. `ImportFromFile("migration.csv")` — on success the vault is already saved.
5. **Securely delete** the plaintext file (and any copies in Recycle Bin / cloud sync folders).

## Failure modes (from tests)

Core records failures as `ImportingDataFailed` / `ExportingDataFailed` activities with `FieldName = ImportExportError` and `FieldValue = <ImportExportError member name>`. The WPF client localizes the reason via `EnumValue_ImportExportError_*` keys; the full Message column uses `Activity_ImportingDataFailed` / `Activity_ExportingDataFailed` (`Import failed because {0}` / `Export failed because {0}`).

| Situation | `ImportExportError` | English reason (`EnumValue_ImportExportError_*`) |
| --------- | ------------------- | ------------------------------------------------ |
| File missing | `ImportFileNotAccessible` | import file is not accessible |
| Extension `.txt` (or anything but `.json` / `.csv`) | `ExtensionFileNotSupported` | file extension type is not supported |
| Headers only / no rows | `NoDataToImport` | no data to import |
| Service name already in the vault | `ServiceAlreadyExists` | a service already exists |
| Blank service name | `BlankService` | a service is blank |
| Missing CSV header | `CSVHeadersDontMatch` | the CSV header does not match |
| Broken JSON, or a `null` in the settings or the services | `ImportFileDeserializationFailed` | import file deserialization failed |
| Broken CSV cells | `IncorrectCSVFormat` | the CSV format is incorrect |
| Settings would set `LogoutTimeout`, `CleaningClipboardTimeout`, or `ShowPasswordDelay` to `0` | `SecurityTimeoutsDisabled` | imported settings would disable session security timeouts |
| A numeric setting, or an account's `PasswordUpdateReminderDelay`, is negative or above its maximum | `ValueOutOfRange` | an imported value is out of range |
| Export destination already exists | `ExportFileAlreadyExists` | export file already exists |

JSON import **refuses** settings that disable session exposure controls (`LogoutTimeout`, `CleaningClipboardTimeout`, or `ShowPasswordDelay` equal to `0`). Those values may still be set manually in the UI (with security alerts); crafted import files cannot apply them.

Import also **refuses** a value out of its bounds (`ValueOutOfRange`): each numeric setting and `PasswordUpdateReminderDelay` accept `0` up to the `Max*` constant on `ISettings` / `IAccount` (`LogoutTimeout` 1 440 minutes, `CleaningClipboardTimeout` 3 600 seconds, `ShowPasswordDelay` 3 600 000 ms, `NumberOfOldPasswordToKeep` 1 000, `NumberOfMonthActivitiesToKeep` and `PasswordUpdateReminderDelay` 1 200 months).

JSON import **refuses** a file with a `null` anywhere below its top level, so inside `Settings` or `Services` (`ImportFileDeserializationFailed`). An export never writes one: leave the property out, or use `""`. `Settings` or `Services` itself may be `null` or missing. Earlier versions imported some of these files, and the vault could not be shown any more. Such a vault opens again: at login, a `null` text reads as empty, a `null` old password is left out (the latest one takes the current password), and `null` alerts are the default ones. The next `Save` writes the repaired values.

Import checks the whole file before changing the vault: whatever the error, no setting is applied and no service is imported.

URL handling on import: a service URL is kept only if it is an **absolute `http` or `https`** URI (`ServiceUrlHelper`); otherwise `Url` is `null`. Relative paths, `file:`, UNC, and custom schemes are dropped. The WPF client uses the same allowlist when opening a URL in the browser (`https` direct; `http` after confirmation).

Import files larger than **64 MiB** are refused with `ImportFileTooLarge` before the content is loaded into memory.
