# WPF Client

The Windows desktop app lives in `GUI/WPF`. It is MVVM with a small service locator (`AppServices`) instead of a DI container, so ViewModels stay unit-testable. The project currently has no NuGet packages either; keep it that way unless a Windows-only capability cannot be done with the BCL.

**MVVM conventions:** feature ViewModels live in the host-agnostic `GUI/Presentation` project (the login window binds the shared `LoginViewModel`; `VisiblePasswordBox` keeps its hold-to-reveal state in the shared `SecretField` and is the account's password editor, an `ISecretInput` that `AccountViewModel` reads only on a commit, never as it is typed in, since each password change scans the alerts again). They inherit `ObservableObject` (`SetProperty` / `OnPropertyChanged`) and expose `RelayCommand` for user actions. Prefer `{Binding}` / `ItemsSource="{Binding …}"` over code-behind assignments. Keep code-behind for focus, list selection, and secret lifecycle (`VisiblePasswordBox`, `SetDataContext`). The way from the login to the vault and back is shared too: `MainWindow` owns a `ShellCoordinator`, which drives the windows through the `IShellNavigator` port (`WpfShellNavigator`) and hands the vault window a `VaultSurface`, which decides when the window closes and ends the session with it. The session never depends on the window for that: it also ends when the window fails to close, or is gone without a word. The way out of the app is shared the same way: `MainWindow` asks its `AppExitCoordinator` before it closes and tells it how the vault ended; the coordinator asks about a running offline leak-database update and drives the windows through the `IAppExitHost` port (`WpfAppExitHost`). So is the clipboard: `ClipboardService` decides when a copy is cleared, and when to try again, on top of the `IClipboardPlatform` port (`WpfClipboardPlatform`: the formats that keep a copy out of the clipboard history, and the history scrub). And so is the start: once `App.OnStartup` has set the ports of the shared `AppServices`, `AppBootstrapper.Start` loads `config.json` and the offline leak filter, applies Windows' language and theme, and updates the filter when it is due; `DesktopAppPaths` picks the folders ([Vault files and logs](#vault-files-and-logs)). Marshal worker-thread callbacks with the shared Presentation `UiThread.Post` / `UiThread.Send`. Session, alerts and clipboard (`IClipboardService`) come from the shared Presentation `AppServices`. Busy UI uses bindable `IsBusy` on shells (e.g. `LoginViewModel`) plus `WindowHelper.SetIsBusy` wait-cursor for modal save/import flows. Field dirty/unchanged brushes live in `FieldStateBrushes` (synced from the active theme).

Target framework: `net10.0-windows10.0.18362.0`. Light and dark WPF resource dictionaries; the app draws its own title bars (`StrataChrome`), which follow the active appearance.

## Localization

UI strings live in the shared `GUI/Presentation/Localization/`:

* `Strings.resx` — English (neutral / fallback)
* `Strings.fr.resx` — French
* `LocalizationService.Supported` — combo-box registry (`System` + shipped cultures)
* `{loc:Loc KeyName}` in XAML (live binding via `LocalizationCatalog`); `Strings.KeyName` / `Strings.Format(...)` in C#. Each host has its own `LocExtension` over the same catalog.
* `LocalizationService.Culture` is the culture of every text, number and sort, on any thread: the one `Apply` was last given. A host never sets the culture of a thread: .NET gives the thread its former one back as soon as the asynchronous method that changed it returns.
* `LocalizationService.Apply` refreshes the catalog, then raises `LanguageChanged`. WPF subscribes once at startup (`LanguageAwareNotify.Install`) to refresh open windows via `ILanguageAware` (titles, combos, computed labels) — **no restart required**

`GUI/WPF/Localization/` keeps only the WPF-specific pieces (`LocExtension`, `ILanguageAware`, `LanguageAwareNotify`).

**Live-refresh contract:** every dialog `Window` implements `ILanguageAware` and, in `OnLanguageChanged`, forwards to its DataContext (`this.ForwardToDataContext()` or the typed ViewModel) before rebuilding any code-behind snapshots (combo `ItemsSource`, progress text, window title). Static XAML text should use `{loc:Loc …}` so it does not depend on that walk. `LanguageAwareNotify` isolates failures so one window cannot skip the others.

**Session vs login language:** while a vault session is open, UI culture must follow the vault's language (`ApplySessionLanguage`, from `user.Settings.Language`). Never call `LocalizationService.Apply(LocalizationService.SystemCode)` alone over an active session (that ignores the vault language and leaves the combo on `fr` while labels stay English). `ShellCoordinator` applies the vault's language and theme before showing it, and Windows' on the way back to the login, once the vault's session has ended (a session open on another vault would keep its own); post-settings re-apply goes through `ApplySessionLanguage`.

Language is a **vault** setting, under **User settings** (`ISettings.Language`: `System`, `en`, `fr`, …). `System` follows the OS UI language when a satellite ships, otherwise English. With no vault open (login screen, after logout) the client uses `System`; an empty or unknown vault language does the same and shows as **System**. On login the client applies the vault's language; on logout it goes back to Windows'. Open windows update immediately via `ILanguageAware`. App Settings has no language: a `config.json` written by 2.0.0, which still carries `Language` (or `Theme`), loads as before and loses it on the next save.

## Theme

Color brushes live in `GUI/WPF/Themes/DarkTheme.xaml` and `LightTheme.xaml` (same keys). Control styles in `Controls.xaml` use `{DynamicResource}` so a dictionary swap repaints open windows — **no restart required**. `ThemeService.Apply` also notifies `IThemeAware` surfaces (code-behind brushes on account/service fields); the title bars, part of each window's template, repaint with the rest.

Theme is a **vault** setting, under **User settings** > **Settings** (`ISettings.Theme`: `System`, `Light`, or `Dark`). `System` follows Windows `AppsUseLightTheme`. With no vault open (login screen, after logout) the client uses `System`; an empty or unknown vault theme does the same and shows as **System**. On login the client applies the vault's theme; on logout it goes back to Windows'. If the preference in use is `System`, an OS light/dark change is applied live.

The accent color is a **vault** setting too, picked from a row of swatches under the theme (`ISettings.Accent`: `Mint` (default), `Sky`, `Blue`, `Violet`, `Pink`, or `Lime`). With no vault open the client paints `Mint`; an empty or unknown vault accent does the same and shows as `Mint`. Like the theme, the vault's accent is applied on login and `Mint` again on logout. Each theme dictionary gives every choice its own color (`AccentChoice.<Code>`: soft tints in dark, deep tones in light, none less readable than the mint; red, amber and green stay with danger, warning and success). `ThemeService.Apply(theme, accent)` (behind `IThemePlatform.Apply` and `ISessionService.ApplySessionAppearance`) paints the chosen color into `AccentBrush`, `AccentSoftBrush`, `ChangedBrush`, `EditedBorderBrush` and `Glow.SoftColor`, each keeping the opacity its theme gives it, in the same pass as the theme: a theme and an accent that change together (login, logout, closing User settings without saving) cost one dictionary swap and one crossfade. As with language and theme, a picked swatch is previewed at once; closing User settings without saving restores the saved accent. Saving User settings keeps an empty language, theme or accent as long as it is still the one shown (**System**, `Mint`), so the vault records no change nobody made.

Do not put UI strings in Core, Utils, or Interfaces. The vault persists **stable** data (enum member names, field names, `ISettings.FollowAppCode` = `app` when the language, theme or accent color is cleared back to the client's default). The WPF client localizes at display time. Default service/account names (`Msg_NewServicePrefix`, `Msg_NewAccountPrefix`) are written in the current UI language.

Account identifiers are typed in Interfaces (`IdentifierType` + `IIdentifier.Value`). WPF may show emoji **glyphs** beside a value (`IdentifierViewModel.TypeGlyphs`) for readability; those glyphs are **display-only** and are never stored in the vault, JSON export, or CSV. The services list filter bar has a glyph-only type ComboBox next to Identifiant (`IdentifierViewModel.FilterTypeChoices`, including All = `✳️` / `AllIdentifierType`); the selected type is UI-only and never persisted.

### Key prefixes

| Prefix | Role | Example |
| ------ | ---- | ------- |
| `Menu_` | Menu items | `Menu_Save` → `_Save` |
| `Label_` | Labels, checkboxes, column headers | `Label_Username` |
| `Title_` | Window / dialog titles | `Title_UserSettings` → `{0} - User settings` |
| `Msg_` | MessageBox / busy / status text | `Msg_OpeningDatabase` |
| `Login_` | Text of the login screen, what a session left to tell included | `Login_CloseFailed` |
| `Error_` | Why something failed, put in the middle of another message: lower case, no final dot | `Error_VaultFull` |
| `Filter_` | File dialog filters (Win32 form: label, then `*.ext` patterns; translate the label only) and “All” | `Filter_Pku` |
| `IdentifierType_` | Identifier type labels (insert dialog, services filter tooltip / All) | `IdentifierType_Email`, `IdentifierType_All` |
| `FieldName_` | Field names inside activity sentences | `FieldName_ServiceName` → `service name` |
| `EnumValue_*_` | Short enum labels (filters, combo boxes) | see below |
| `EnumValue_ImportExportError_*` | Import/export failure reasons in activity messages | `EnumValue_ImportExportError_NoDataToImport` → `no data to import` |
| `Activity_` | Full activity **Message** sentences | see below |

When you add a key: update `Strings.resx`, every satellite (e.g. `Strings.fr.resx`), and the typed accessor in `Strings.cs` unless the key is only loaded via `Strings.Get("…")` (dynamic `FieldName_*` / `EnumValue_*` lookups).

### Activity events: two keys per `ActivityEventType`

Each `ActivityEventType` (except `None`) usually needs **two** resource entries. They are not duplicates — they serve different UI surfaces.

| Key family | Used by | Shape | Example (`DatabaseOpened`) |
| ---------- | ------- | ----- | -------------------------- |
| `EnumValue_ActivityEventType_{Member}` | `EnumHelper.ToReadableString` → filter combo / Event type column | Short noun phrase, no placeholders | EN: `Database opened` · FR: `Base de données ouverte` |
| `Activity_{Member}` | `ActivityViewModel` → Message column | Full sentence; `{0}`, `{1}`, … for username / path / etc. | EN: `User '{0}'s database opened` · FR: `Base de données de l'utilisateur '{0}' ouverte` |

```
ActivityEventType.DatabaseOpened
        │
        ├─► EnumValue_ActivityEventType_DatabaseOpened   (filters / Event type)
        └─► Activity_DatabaseOpened                      (Message column)
```

**Translator checklist when adding or changing an event type:**

1. Add / update `EnumValue_ActivityEventType_<Member>` in every language file.
2. Add / update `Activity_<Member>` (and any variants such as `Activity_UserLoggedOutWithoutSaving`) with the correct placeholder count.
3. Wire the Message path in `ActivityViewModel`, `StringsHelper`, and/or `EnumDisplayHelper` depending on event shape.
4. Keep Core persistence unchanged: store enum names and field ids, never translated text.

Other enum labels follow the same `EnumValue_{EnumType}_{Member}` pattern (optional `EnumValue_AccountOption_*`, `EnumValue_AlertKind_*`, `EnumValue_ImportExportError_*`, `EnumValue_Theme_*`). Activity `FieldValue` for `AlertsToNotify` is a comma-separated list of `AlertKinds` ids; `EnumDisplayHelper` maps those onto `Label_Notify*` strings. Import/export failure reasons use `EnumValue_ImportExportError_{Member}`; theme preference values use `EnumValue_Theme_*`, accent color values `EnumValue_Accent_*`. Empty user language/theme/accent is logged as `app` (`ISettings.FollowAppCode`; older logs may still have `(app)`) and displayed via `EnumValue_FollowApp` (**Default**).

`FieldName_*` keys localize the middle of ItemUpdated-style sentences (`Strings.Get($"FieldName_{activity.FieldName}")`). If Core starts persisting a new field name, add a matching `FieldName_` entry or the UI falls back to the raw key.

### Adding a language

1. Copy `Strings.resx` → `Strings.xx.resx` and translate values (keep key names). Pay special attention to **both** `EnumValue_ActivityEventType_*` and `Activity_*` for every event.
2. Append `new("xx", "Native name")` to `LocalizationService.Shipped`.
3. Run `LocalizationTests` (in `UnitTests.Presentation` and `UnitTests.Windows`) — they loop every non-English entry in `Shipped` (`Case02_SatelliteResources_ContainEveryNeutralKey`, etc.), so a new satellite is covered automatically once registered.

## User settings — credentials confirmation

Saving **User settings** that change the username or ordered master passkeys (or creating a new vault) opens `CredentialsConfirmationView` before mutation / `SaveAsync`:

| Flow | Prompts |
| ---- | ------- |
| **New user** | Re-type the **new** username + passkeys (in order) |
| **Update** when username or passkeys changed | Re-type the **old** credentials, then the **new** ones |
| **Update** settings only (timeouts, language, theme, alerts, …) | No credentials dialog |
| **Delete** vault | After the two Yes confirmations, re-type the **old** credentials |
| **Open User settings** (vault loaded) | Re-type the **old** credentials (gate for settings + export UI) |
| **Export** JSON / CSV | After save-pending (if dirty), confirm the **plaintext warning**, then pick the file (no second credentials prompt) |

Entry is progressive (username, then each passkey) **without rollback** — the same **deliberate** rule as progressive login, not a dialog bug. A mistype **intentionally poisons** the in-dialog sequence; typing the remaining correct factors cannot recover it. **Escape** clears the poison and restarts the sequence (it does **not** cancel the dialog — close the window / X to abort and skip the action). Failures are silent (no “wrong factor” toast). Passkey fields use `SecurePassword` through `PasswordBoxSecretInput` (unmanaged BSTR wiped) like login; **Enter** goes to `CredentialsConfirmationViewModel.SubmitUsername` / `SubmitPasskey`, which reads the passkey box once and clears it before checking the factor. The ViewModel keeps only an accepted-count / poison flag, not typed secrets. After a successful credentials change, the client clears the on-screen secrets and ends the session so the next open uses the new onion.

The prompt is a modal owned by the window that is active when it opens: the vault window, User settings, or an alert or Activities window. When the session ends while it is open (auto-logout), it closes with that window (the vault window closes the alert and Activities windows) and the action is cancelled; User settings closes with the session too (`UserSettingsViewModel` asks to close on `DatabaseClosed`). User settings act only on the vault they opened on: an action whose prompt is answered after the session ended changes nothing. Closed while a new vault is being created, they still save the values chosen for it, then close it; only a failure is shown.

This is **intentionality / anti-mistype**, not cryptographic re-auth of an unlocked session: User settings may already show the current passkeys, and Core does not enforce the prompt. See [[Security]].

## User settings — import and export

While logged in, **User settings** offers **Import** (`.json` or `.csv`) and **Export → JSON / CSV**. Opening User settings already required credentials. Unsaved edits are saved first after confirmation (`Msg_SaveBeforeContinue`). **Export** then shows a **plaintext warning** (interop is cleartext; backup = `.pku`) before the save-file picker — no second credentials prompt. A failure dialog gives the localized reason (`Msg_ImportFailed` / `Msg_ExportFailed`), which the Activities grid keeps (`ImportingDataFailed` / `ExportingDataFailed`). A chosen file that cannot be opened is told too (`Msg_PickedFileFailed`). The file of an export that fails is in clear: the client deletes it, and says so when it cannot (`Msg_ExportLeftInClear`). The same goes when the session ends first (`Msg_SessionEndedBeforeExport`). When the save that follows an import fails, the imported data stays in the vault as unsaved changes. JSON export/import includes settings; CSV is services/accounts only (import accepts comma- or tab-delimited rows; export is tab-separated — see [[Import Export]]).

## Dialogs

ViewModels ask the user through the shared async Presentation `IDialogService` (the shared `AppServices.Dialogs`: `ConfirmAsync`, `ErrorAsync`, `Pick*Async`, `ShowAsync(request)`). WPF window hosting and the blocking messages of code-behind that cannot await (for example the handler of unhandled exceptions) go through `IWindowDialogService` (`AppServices.Dialogs` of the WPF project): `ShowDialog`, `ShowSingleton`, and `Warn` / `Error`. The same `DialogService` instance backs both. `ConfirmAsync` respects its cancellation token: an already cancelled token answers **Cancel** without a window, and a token cancelled while the prompt is open closes it with **Cancel**, so no answer is applied to a state that is gone (the vault services window cancels it when the session ends). Item navigation uses the shared `INavigationService` (`ItemNavigationEventArgs`), handled by the vault's `UserServicesViewModel` (`NavigateToAsync`): it clears the filters, selects the service or account even when a filter hid it, and raises `SelectionRestored`, on which the vault window comes forward and scrolls to the selection; the user's own Id opens User settings, and an Id the vault does not hold is reported; nothing happens while the vault saves. Thin static `Show*` helpers on views may remain as wrappers that call `Dialogs.ShowDialog`. Themed prompts use `ThemedMessageBoxView` — not `System.Windows.MessageBox.Show`. Shared issue lists (passkey quality / security settings) use `IssuesAlertView` with a parameterized footer; their ViewModels open the user or app settings themselves (`ShowAsync`) and ask to close once those are closed. `CredentialsConfirmationView` goes through `Dialogs.ShowDialog` like the other modals, so the window active when it opens owns it. The button of an asynchronous command is disabled while the command runs: when its modal closes, the keyboard focus goes to the window behind it, not back to the button, so the shortcuts go on working and one Enter too many does not press the button again.

Enter and Escape act only on the control where they are pressed (`StrayKeys`, in every window). Buttons and message boxes act when the key goes down, the fields that submit when it is released, and the focus may have moved in between: held on a button, Enter would answer the question that it opens; closing a message with Enter would submit the field behind it again. So once the focus has moved, what the key still sends is ignored, repeats and release alike, until it is pressed again. On its control a held key repeats as usual (**Move up**), and it still goes down the rows of a table.

Windows shown through `ShowAsync` follow the host-neutral dialog contract of Presentation: the ViewModel implements `IDialogViewModel<TResult>`, and the window closes on `CloseRequested`. The generator, QR code, credentials confirmation, identifier insertion and User settings windows call `OnClosed` from their `Closed` handler, so timers, secrets, subscriptions and the settings' live preview are released whatever closed the window; app settings and the issue alerts dispose their ViewModel, which is what their `OnClosed` does. The `UserSettingsRequest` handler first asks for a `UserSettingsAccess` (`RequestAsync`: the old credentials when a vault is open), which `UserSettingsViewModel` cannot be created without. It shows nothing when it gets none: the user gave up, or that vault is no longer open once they are typed (auto-logout closes it before the session ends). An access serves once, and for that vault only. Identifier insertion keeps only view glue: Enter, Escape, a pick in the list and the type radios go to `InsertIdentifierViewModel` (`Submit`, `Cancel`, `Pick`, `Type`), and **All** resolves to the type of the known identifier with the same value, else to the detected one. The window opens on the row's type, or on **All** for a blank row; a type changed there wins over the one the row detects from the new value. The generator, credentials confirmation and identifier insertion helpers return the ViewModel's `Result`; the other windows give `true` once shown. The ViewModel of the credentials confirmation comes with the request, and `CredentialsPrompt` reads its answer there: only what is typed counts, not what the host returns. Activities and alert windows are singletons (`ISingletonDialogViewModel<TRequest>`): a new request activates the open window instead of opening another, and re-targets it through `Apply` when the request carries something (activities, account password alerts). The generator's `IsActive` (`IActivationAware`) follows the window's `Activated` / `Deactivated`. `ShowAsync` gives `default` for an already cancelled token, without a window; a modal window does not observe a later cancellation: the token of the credentials confirmation ends with the vault, whose window closes those it owns.

## Vault files and logs

* `config.json`, the default vault folder and the offline leak filter sit in the program's folder (`<exe>`) when it is writable, otherwise in `%LocalAppData%\Passkey`.
* **Default database directory** is an app setting (`config.json`, `DefaultDatabaseDirectory`, default `<exe>/raw`) under **App Settings** (`Ctrl+,`). New users are created as `{GetHash(username)}.pku` in that folder (or another path chosen in the save dialog if the user declines the default).
* Opening by username alone (no path set yet) resolves `{DefaultDatabaseDirectory}/{GetHash(username)}.pku` — the same configured folder. Use `Ctrl+O` or a command-line path for vaults stored elsewhere.
* `Ctrl+O` opens an existing `.pku`. A path can also be passed as the **first command-line argument**.
* Rolling daily logs under `%LocalAppData%\Passkey\logs`, wherever the rest is (`DesktopAppPaths.UserLogDirectory`, known before the other folders are looked for). An error is logged by its type and code, never by its message. The MAUI client, not released yet, writes in the same folder and deletes the files older than 14 days.
* A name or a path with characters that do not show, turn the text around or pile up accents is shown with their codes (`[U+202E]`): somebody else may have chosen it. Only the text shown changes.

## When a write fails

What the user asked for, or the last write of a vault: the shared ViewModels tell the failure, and log it. A deferred write of unsaved changes that fails is only logged by Core: the next change, a save or the close writes them again, and the last two tell a failure.

| What fails | What the user gets |
| ---------- | ------------------ |
| **Save** in the services window | The reason (`Msg_SaveFailed`). The vault stays open with its unsaved changes, and saving again works once the cause is gone. When another program replaced the file, it never does: the message says what to do (`Msg_VaultReplacedExternally`). |
| **Save** in User settings | The reason, and the previous settings back (`Msg_UserSaveFailed`). |
| Any save of a **full vault** | The setting that makes room: **Limit activity history to the previous … months**, in User settings (`Error_VaultFull`). Activities still to review are kept. |
| **Save** or **Reset** in App settings | The reason (`Msg_AppSettingsSaveFailed`). The window stays open; the values are used until the app exits. |
| **Import**, **Export** | See [User settings — import and export](#user-settings--import-and-export). |
| **Delete** | The vault stays open (`Msg_VaultDeleteFailed`). Core refuses to delete a file that another program put in the vault's place (`Login_VaultDeleteRefused`). After an auto-logout that came first, nothing is deleted (`Msg_SessionEndedBeforeDelete`). When only the temporary file of an interrupted save resists, the vault is gone, and the message says that this file stays (`Msg_VaultLeftoverKept`). |
| The **last write**, when the vault closes | The vault is closed, and its last changes may not be in the file. The login says so, with the reason, once (`Login_CloseFailed`): after a logout or an auto-logout, and after a window that was closed too. The app then does not exit; closing the login does. |

Closing the services window is ignored while the vault saves, as **Log out** is: the user would not learn that the save failed. Core tells the failure of the last write in `LogoutEventArgs.Failure`, since nobody calls `Close` at an auto-logout. `LoginViewModel` keeps it, and `ShellCoordinator` has it told once the login is back on screen (`TellCloseProblems`): a message over a vault window on its way out would go with it.

## App Settings — offline leak database

Under **App Settings** (`Ctrl+,`), section **Offline leak database**:

* Enable / disable the local HIBP Bloom filter (`LocalLeakDatabaseEnabled` / `LeakFilterConfig.Enabled`). Disabling never deletes the file.
* **Filter quality** (`LocalLeakDatabaseQuality` / `LeakFilterConfig.FalsePositiveRate`): `Balanced` (~1 % FP, ~2.4 GiB), `Strict` (~0.1 %, ~3.5 GiB), or `Paranoid` (~0.01 %, ~4.7 GiB). Applied only on a full build or rebuild; background updates keep the on-disk sizing. If the selected quality does not match the existing `.pkbf`, **Build / Update** offers a full rebuild.
* **Auto-update frequency** in days (`LocalLeakDatabaseAutoUpdateFrequency` / `LeakFilterConfig.AutoUpdateFrequency`, default **7**; **0** = off). When offline use is enabled, a `.pkbf` already exists with its `.ranges` sidecar, and the filter header `BuiltUtc` is older than that many days, the WPF host refreshes the filter at startup via `HibpBloomBuildMode.Update` (incremental). A first full build is **never** started automatically — it is too heavy (~tens of GiB / hours). If the sidecar is missing, auto-update is skipped and the existing `.pkbf` is kept; use **Rebuild** to restore incremental updates. A corrupt `.pkbf` makes Update throw `HibpBloomCorruptException` (auto-update logs and skips); only an explicit **Rebuild** replaces the file.
* The filter path is **fixed in code**, not stored in `config.json`: `pwned-ntlm.pkbf`, in the folder given under [Vault files and logs](#vault-files-and-logs). Build or update via `HibpBloomBuilder` — a full build can take hours; updates revalidate ranges concurrently (`If-None-Match`, default parallelism 64) using the `.pkbf.ranges` sidecar. Manual and automatic runs share one in-process slot (`OfflineLeakFilterUpdateService`); while one is busy, the button reads **Cancel** and stops it. A full build stopped this way resumes from its last checkpoint next time, if the quality is the same.
* Closing the main window or vault services window (X / Alt+F4) while a build/update is running prompts Yes / No / Cancel: finish in the background after locking the vault, cancel and quit, or stay open. Yes leaves no window on screen, ends the session and clears the owned clipboard at once (later if another program holds it); the process then ends with the run. A vault still being opened, unlocked or created at that moment closes as soon as that is done, and an autosave found meanwhile waits for the next login instead of asking. The vault window's answer holds for the whole app: the main window does not ask again. Logout / session timeout skip that prompt. A Windows sign-out asks nothing either: it cancels the run, unless the user already answered Yes (the run then gets up to 30 s). If the session ends while the vault services window's prompt is open (auto-logout), the prompt closes, its answer is ignored, and the client returns to the login screen with the vault locked. Closing **App Settings** alone does not stop a run.
* **Delete offline database** removes the `.pkbf` and its sidecar, and what an interrupted build left (`pwned-ntlm.pkbf.building`, as big as the whole filter, and its own sidecar), even when no build was ever complete. Windows refuses while another copy of the client uses these files: the client says so, and goes on with its filter.

Preferences that *are* persisted (`Enabled`, quality preset, auto-update frequency, vault folder, login idle timeout) live in application-level `config.json`, shared by all vault users — not stored in the `.pku`. Language, theme and accent color are per vault (User settings). Details: [[Security]].

## Alerts in the GUI

Core publishes **per-kind** alert events; the host publishes app-level posture (`IdleLoginDisabled`, `OfflineLeakFilterUnavailable`). `SessionService.Alerts` (`AlertBroker`) subscribes to both, applies `ISettings.AlertsToNotify`, and drives the services-window Alerts menu. Badge colors come from `IAlert.Severity` (`AlertSeverity` on the ViewModel, mapped to brushes by `AlertSeverityToBrushConverter`), not hard-coded kinds.

User settings exposes one checkbox per known kind (`Label_Notify*`). An empty notify list shows a MessageBox. Detail windows: activities review, account passwords (reminder / leaked / weak / passkey-reuse), duplicates, vault+host security settings, and passkey quality. See [[Alerts and Activity]].

## App Settings — login idle timeout

`LoginIdleTimeoutSeconds` (`config.json`, default **5**) is the inactivity budget on the **login** window before typed credentials and any half-open session are cleared.

* **0** disables the idle reset (no countdown, no automatic clear). Not recommended: typed factors can remain on the login window indefinitely; the host raises `IdleLoginDisabled`.
* While the timer is armed, the window title appends a live countdown (`Title_IdleResetCredentialTimeout`, e.g. ` - Credentials reset in 5`).
* Typing on the username or passkey field restarts the budget; Escape still clears immediately.
* Open / Login awaits pause the timer; it is re-armed only when something remains to protect (typed username or half-open session).

This is separate from the vault **session** auto-logout (`ISettings.LogoutTimeout` minutes) described under Session protection.

## Login

1. Username
2. Each passkey **in order**

Escape cancels and closes the half-open session. That is required: there is no passkey rollback (see [[Security]]). Inactivity on this screen also clears credentials after `LoginIdleTimeoutSeconds` when that setting is non-zero.

The GUI keeps the typed secret in `PasswordBox.SecurePassword` and reads it through `PasswordBoxSecretInput`, the WPF adapter of the shared `ISecretInput` port: the unmanaged BSTR is zeroed in a `finally` block (`Marshal.ZeroFreeBSTR`) before the read returns. `LoginViewModel.SubmitPasskeyAsync` takes the `ISecretInput` itself: it reads the box once and clears it before `LoginAsync` runs, even when the passkey cannot be used. While a passkey is being checked, the box is neither read nor cleared. The short-lived managed `string` passed to Core remains subject to the usual .NET GC limitations.

`Create` already logs the user in; the new-user flow must not call `Login` again on that session.

## Shortcuts

| Shortcut | Action |
| -------- | ------ |
| `Ctrl+O` | Open vault |
| `Ctrl+N` | New user |
| `Ctrl+,` | App Settings (default vault folder, login idle timeout, offline leak database) |
| `Ctrl+P` | Password generator. Each password it generates (the one shown on opening, on first activation if it lands before, **Regenerate** or an option change) is copied at once and cleared after the open vault's delay, or after 30 s with no vault open (`ClipboardPolicy.NoVaultAutoClearAfter`); not a result that lands once the generator is no longer the active window or after the session changed. **Copy** is cleared after the same delay. With a vault that never clears the clipboard, only **Copy** copies, with no auto-clear |
| `Ctrl+Shift+L` | While the services window is open: copy the selected **identifier** to the clipboard; it does nothing while the vault saves |
| `Ctrl+Shift+P` | Copy the selected **password** to the clipboard. Like **Copy**, it first commits an edit in progress in the password box; it does nothing while the vault saves |
| `Ctrl+C` / `Ctrl+X` | Copy or cut what is selected in any field, or copy the rows selected in Activities and the alert lists; cleared after the open vault's delay, or after 30 s with no vault open |

These shortcuts are window key bindings (`Ctrl+C` and `Ctrl+X` are the fields' and the lists' own), not global hotkeys: they copy via `IClipboardManager` only and never paste into another application. Copies carry the formats that keep them out of Windows clipboard history, the cloud clipboard and clipboard monitors, and a private one that marks them as the client's (`Upsilon.Apps.Passkey.Copy`); the clipboard still auto-clears after `ISettings.CleaningClipboardTimeout`, and older history entries are scrubbed through `RemoveAllOccurrenceAsync`.

`Ctrl+C` and `Ctrl+X`, from the keyboard (`Ctrl+Insert` and `Shift+Delete` included) or from the field's menu, go the same way: `SelectionCopy` handles WPF's Copy and Cut commands before WPF does, for every text box and grid, since WPF would write the clipboard directly. The Copy and Cut keys that some keyboards have reach it through each window, by the style they all share (`StrataWindow`). Do not call `TextBox.Copy()` or `Cut()` from code: they skip these commands. A text that Windows refuses stays in its field instead of being cut. Once a cut text is cleared from the clipboard, the field's own undo (`Ctrl+Z`) brings it back, as long as the field still shows the same item. Rows are copied as text, one per line, with tabs between the columns.

The strip under the password counts down to the clear, and **Clear now** does not wait for it. When another program holds the clipboard at that moment, the strip says that the text is still there, and the clear is tried again after 5, 10, 20 and 40 s, then every minute, until the copy is gone. **Clear now** starts these waits over. Each refused try can freeze the window for about a second, because WPF itself tries each clipboard call for that long; the wait before the next one starts once it is over. A text that cannot be read and does not carry the client's private format was copied by someone else, and is left alone: Windows waits for its program, which may no longer answer, at each try.

## QR codes

Identifiers and passwords can be shown as a QR matrix generated **in-process** (`Core/Utils/QrCode.cs`, no network). The window closes after `ISettings.ShowPasswordDelay` milliseconds when that setting is non-zero (`0` means until dismissed). The password's QR button first commits an edit in progress, so it shows the stored password. Anyone who can see or photograph the screen can capture the secret.

## Session protection

* **Login idle reset** after `LoginIdleTimeoutSeconds` of inactivity on the login window (app setting; `0` = off). Credentials and any half-open session are cleared; the title bar shows the countdown.
* **Auto-logout** after `LogoutTimeout` minutes of inactivity once logged in. The database file handle is released. The vault window closes when its `VaultSurface` asks it to (`CloseRequested`), as after a logout, or an exit prompt answered Yes or No. However it closes, it closes the windows it owns first, deepest first (`WindowHelper.CloseOwnedWindows`), and so does closing an alert or Activities window: Windows destroys owned windows without closing them, and WPF then never returns from a modal one's `ShowDialog`, so the login window would never come back.
* On process exit, `AppExitCoordinator.OnProcessExit` closes any open vault, in case `MainWindow.Closed` did not run first, and clears a copy still waiting for its auto-clear, the generator's at the login screen included. Only then does it wait for a running offline leak-filter job: up to 30 s when the user let it finish, else it is cancelled and gets 15 s (see Offline leak database above). A clear refused so far, because another program held the clipboard, is tried one last time at the very end (`ClearBeforeExit`), even when there was no job to wait for.
* Unhandled UI exceptions are logged and marked handled so a single dialog failure does not tear down the process. AppDomain / unobserved-task exceptions are logged and flushed. All of them with their type, code and stack, without their message.

## Autosave in the GUI

Unsaved edits are kept in the `.pku` ZIP `autosave` entry. On the next login, `AutoSaveDetected` fires. The dialog must run on the UI thread because the event is raised from a worker thread when using `LoginAsync`.

The WPF client uses a Yes / No / Cancel prompt and maps it as follows:

| Dialog | `AutoSaveMergeBehavior` | Effect |
| ------ | ----------------------- | ------ |
| **Yes** | `MergeAndSaveThenRemoveAutoSaveFile` | Apply autosave, persist, remove the ZIP entry |
| **No** | `DontMergeAndRemoveAutoSaveFile` | Discard autosave and remove the ZIP entry |
| **Cancel** | `MergeWithoutSavingAndKeepAutoSaveFile` | Apply autosave **in memory only**, keep the ZIP entry |

`DontMergeAndKeepAutoSaveFile` is not in the dialog: the login uses it when the user already left (exit or reset) before the dialog could show, so that the next login asks. The dialog wording (“Cancel to ignore”) means “do not decide yet”: Cancel still merges into the open session; it does not leave the in-memory model untouched. Full enum meanings: [[Vault Format]].

## Manual smoke (GUI)

After changes that touch login, clipboard, or keyboard shortcuts, verify on Windows:

1. Create a new vault (multi-passkey): confirm the **new** credentials dialog, then reopen with the same ordered passkeys.
2. Mistype a passkey, then close/reopen and log in correctly (progressive login, no rollback).
3. On the login window, confirm the title countdown and that idle reset clears credentials after `LoginIdleTimeoutSeconds`; set **0** in App Settings and confirm the timer stays off.
4. Change username or a master passkey in **User settings**: confirm **old** then **new** credentials; cancel (close dialog) must skip the save; after a successful change the session ends.
5. Change only non-credential settings (timeouts / theme / alerts): no credentials dialog.
6. **Export** JSON or CSV: after save-pending, confirm the plaintext warning (cancel skips export); then pick the file.
7. **Delete** vault: after the two Yes dialogs, confirm **old** credentials (cancel skips delete).
8. Copy an account password; confirm the clipboard clears after the configured timeout. Then have another program hold the clipboard past the timeout, set to 10 to 20 s for this: run the first PowerShell line below, type the second one without running it, copy a password, then run it. The strip says that the text is still in the clipboard; within a minute after the release (30 s), the clipboard is empty and the strip gone. Do it again, and exit after the release while the strip still says so: the clipboard is empty.
   ```powershell
   Add-Type -Namespace W -Name C -MemberDefinition '[DllImport("user32.dll")] public static extern bool OpenClipboard(IntPtr h); [DllImport("user32.dll")] public static extern bool CloseClipboard();'
   [W.C]::OpenClipboard([IntPtr]::Zero); Start-Sleep 30; [W.C]::CloseClipboard()
   ```
9. Idle until auto-logout; confirm the session closes and the vault file is released. Repeat while the **User settings** credentials prompt is open, then while the **Delete** prompt is open over User settings: the prompts, User settings and the vault window close, and the login window is usable. Repeat with the prompt opened from a passkey-quality or security-settings alert (**Open user settings**), then from **Activities** (**Go to item** on an activity of the vault itself): it closes with that window.
10. In the services window, press Ctrl+Shift+L / Ctrl+Shift+P: the selected identifier / password is copied (never pasted) and cleared after the timeout. Type a new password and, without leaving the password box, press Ctrl+Shift+P: the typed password is stored, then copied. Type another one and press Ctrl+S: it is saved.
11. Show a password as a QR code and confirm the window closes after the configured delay.
12. Close the services window while an offline leak-database build/update is running: Yes / No / Cancel (finish after vault lock, cancel, or stay open), asked once. Repeat from the login window with no vault open. After Yes no window is left and the process ends with the run; after No the app exits; the log has no `Unhandled UI exception`.
13. Password generator (`Ctrl+P`) with a vault open: the password shown on opening is in the clipboard, and **Regenerate** replaces it; each one is absent from `Win+V` history and cleared after the vault's timeout. With no vault open, the same happens with a 30 s timeout, **Copy** included; opening a vault meanwhile does not clear it sooner, exiting does.
14. In a field of the vault (notes, an identifier), select text and press `Ctrl+C`, then do it with the field's menu: the text is absent from `Win+V` history, the strip under the password counts down, and the clipboard clears after the vault's timeout. `Ctrl+X` does the same and empties the field; once the clipboard is cleared, `Ctrl+Z` brings the text back. Select rows in **Activities** and press `Ctrl+C`: they paste into a spreadsheet, one per line, and are cleared too. On the login window, the username copied with `Ctrl+C` is cleared after 30 s.
15. In the services window, open a dialog with the mouse (add an account, delete one, **App settings**), close it, and press `Ctrl+F` without clicking: the filter takes the focus. Answer the deletion question by holding `Enter` down for a second: only one account goes.
16. In a service with many accounts, add one: it is last in the list, selected and in sight. Delete one in the middle, then undo: it comes back at its place, selected. Undo and redo a few edits with the mouse: the number of changes comes and goes on the **Save** button, and no button moves.
17. With the keyboard only, in the services window: hold `Enter` down on **+ Add**, then on **Delete**. The window that opens stays there, unanswered, until `Enter` is pressed again. Log out with `Enter` and type at once: the text goes to the username field. Press `Enter` on a username without a vault, then again on the message: it closes for good, and the username stays.
18. In **App settings**, start the build of the offline leak database, then press **Cancel**: it stops, and the button reads **Build / Update** again. **Delete offline database** then asks for a confirmation, and removes `pwned-ntlm.pkbf.building` and its sidecar.
19. With a vault open, make its `.pku` read-only in Explorer (**Properties**), change an entry and save: a message gives the reason, and the change stays unsaved. Clear the attribute and save again: it works.
20. Copy the `.pku` of a vault, open the vault, change an entry and save. In Explorer, rename its file and give its name to the copy, as a sync client that puts back an older version does. **Delete** the vault: the client refuses, and the copy stays. Close the services window: the login comes back instead of the app exiting, and says that the last changes may not be saved. Closing the login exits. Do it again with a logout, then with an auto-logout.
21. Fill a USB stick (`fsutil file createnew E:\fill.bin <free bytes>`, as an administrator), then **Export** to it: a message says that the export failed, and nothing is left of it on the stick. Delete `fill.bin` and export again: it works.

There is no UI automation (FlaUI / WinAppDriver). Login `PasswordBox`, keyboard shortcuts, themed confirmation dialogs (`ThemedMessageBoxView`), and `CredentialsConfirmationView` stay out of the automated suite — [[Testing and CI]]. ViewModel coverage for the confirmation sequence lives in `CredentialsConfirmationViewModelTests`.
