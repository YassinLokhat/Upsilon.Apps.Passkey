# Security

Upsilon.Apps.Passkey is a **local-only** password manager. Security is the core feature. This page is the wiki view of [`SECURITY.md`](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/blob/master/SECURITY.md); if they drift, treat the repository file as authoritative for supported versions and reporting SLAs.

Related: [[Vault Format]], [[Threat Model]], [[Alerts and Activity]].

## Supported versions

Each component is versioned **independently**. Security fixes apply to the latest released version of each component only.

<!-- BEGIN:versions-summary -->At the time of writing, `Upsilon.Apps.Passkey.GUI.WPF`, `Upsilon.Apps.Passkey.Core`, `Upsilon.Apps.Passkey.Utils` and `Upsilon.Apps.Passkey.Interfaces` are on **2.1.x**. Each assembly is versioned independently and may diverge.<!-- END:versions-summary -->

<!-- BEGIN:versions-supported-table -->
| Component (assembly) | Supported version | Supported |
| -------------------- | ----------------- | --------- |
| `Upsilon.Apps.Passkey.GUI.WPF` | 2.1.x | Yes |
| `Upsilon.Apps.Passkey.Core` | 2.1.x | Yes |
| `Upsilon.Apps.Passkey.Utils` | 2.1.x | Yes |
| `Upsilon.Apps.Passkey.Interfaces` | 2.1.x | Yes |
<!-- END:versions-supported-table -->

Any version older than the latest release of a given component is not supported. Source of truth: [`versions.json`](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/blob/master/versions.json).

## Reporting a vulnerability

**Do not open a public GitHub issue.**

* **GitHub Security Advisories** (preferred): [Report a vulnerability](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/security/advisories)
* **Email:** contact@yassinlokhat.com

Include when possible: impact, step-by-step reproduction or a proof of concept, affected component and version, suggested remediation.

What to expect:

* **Acknowledgement** within 7 days
* **Initial assessment** within 14 days (accepted, needs more information, or declined with a rationale)
* **Fix and disclosure:** accepted reports are fixed on a private branch and released as soon as reasonably possible. Coordinated disclosure is preferred; credit is given to reporters who wish to be acknowledged

Non-security bugs: public [GitHub issues](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/issues).

## Supply chain

All cryptography is implemented in `Utils/CryptographyCenter.cs` on the .NET BCL. **Core, Utils, Interfaces, Presentation, and the WPF GUI refuse any third-party NuGet package at build time.** The MAUI client (in progress, not released) may only reference the `Microsoft.Maui.*` packages it lists by exact name. Every restore uses nuget.org only and requires its repository signature. GitHub CodeQL scans a Release build of production projects (tests excluded), and the MAUI client once per platform, on every push (any branch) and weekly. CodeQL is not a NuGet dependency of those libraries.

All security-relevant randomness uses `System.Security.Cryptography.RandomNumberGenerator` (keys, salts, nonces, generated passwords via `GetInt32`). `System.Random` is never used for secrets.

## At rest

Ordered master passkeys form an AES-256-GCM onion (HKDF-SHA256 per layer) after PBKDF2-HMAC-SHA-512 stretching. Username hash is an implicit first layer. Sticky KDF header + KDF floor: [[Vault Format]].

The activity log uses RSA-4096 hybrid encryption plus a login-time seal: [[Alerts and Activity]]. The activity ZIP envelope does not store a cleartext username.

## In memory

Once unlocked, account passwords, password history, master passkeys, and the RSA private key are held as `IProtectedSecret` values produced by the `ISecretMemoryProtector` injected at Create/Open. The Utils default (`SecretMemoryProtector` → `ProtectedSecret`) wraps them as AES-256-GCM ciphertext under a random, process-wide session key. Plaintext exists only for the duration of `Reveal()` (display, copy, re-encrypt, or JSON persist into the `.pku` onion). `ToString()` never returns the secret (`***`), so a protected value cannot leak into logs or activity messages by accident.

The session key never leaves RAM and dies with the process; a dump of the wrapped blobs after exit is worthless. Persistence still stores plaintext JSON **inside** the onion-encrypted `database` / `autosave` entries — in-memory wrapping is not a second at-rest scheme. Core depends only on the Interfaces ports; hosts may substitute another `ISecretMemoryProtector` without changing Core.

Session **Undo/Redo** (`IEditHistory`) keeps a capped in-memory stack of autosave-shaped JSON deltas (the value each edit replaced and the new one, which may include password/account blobs as plaintext strings) until `Close` / auto-logout. It is never written to the `.pku`. Username and master passkeys are excluded. UI/activity must not surface Old/New values.

`IDatabase.Login` takes a plain `string` passkey (no `SecureString` overload on Core). The WPF GUI copies it out of `SecurePassword` and zeroes the BSTR before `LoginAsync` runs on the managed copy — [[WPF Client]]. The MAUI client (in progress) has no such field: a secret being typed is a managed string, read when it is needed and never bound to a ViewModel. The login clears its field once it is read.

Owned sensitive buffers are wiped with `CryptographicOperations.ZeroMemory` after use: derived AES keys, per-layer UTF-8 HKDF IKM bytes, PBKDF2 buffers in `GetSlowHash`, abandoned onion interlayer plaintext, encrypt-side ciphertext scratch buffers, and `ProtectedSecret` unwrap buffers. Final decrypted UTF-8 strings and other managed password strings are not wiped (see Known limitations).

## Progressive login without rollback

Logging in is **progressive**: each `Login` appends one stretched passkey and attempts decryption. There is **no rollback**. A mistype permanently poisons the current open session until `Close` + `Open`.

Combined with the expensive PBKDF2 stretch on every attempt, an interactive guessing loop becomes high-friction: each wrong guess costs a full slow-hash **and** forces a full reopen (and a fresh stretch of every passkey entered so far) before the attacker can try again. The legitimate user who mistypes must restart the sequence. For that reason the dialog cancels with Escape.

## Session protection

* **Auto-logout** after `ISettings.LogoutTimeout` minutes of inactivity; the file handle is released. Core counts against a wall-clock deadline, so time spent with the process suspended still counts. When the last write of the vault fails then, or at a logout, the vault is closed all the same and the login says that its last changes may be lost.
* **App hidden, then back** (MAUI client, in progress). Leaving the screen closes a QR code, resets an unfinished login, commits a password still in its editor and writes the pending changes, encrypted, in the vault's autosave, then sends the vault to the user's folder. Coming back after 30 s by default (0 to 300, app settings) locks the vault first; at least two minutes are left when the app itself opened a system picker. The longer of a steady clock and the time of day counts, so setting the clock back does not help, provided the host's steady clock also counts the device's sleep, as the Android one does. While the app stays hidden, only auto-logout closes the vault, when the system lets the app run. What was opened before any login (a new vault being filled in, the generator, a question) closes on a return after the same delay, with what it holds. A copied secret whose delay has passed is cleared when the app gets the focus back.
* **Clipboard cleaning** after `CleaningClipboardTimeout` seconds, for the passwords, identifiers and activity messages copied with the client's buttons and shortcuts, and for whatever is selected in its fields and lists and copied or cut (Ctrl+C, Ctrl+X, the field's menu), including OS clipboard history via `IClipboardManager`. When another program holds the clipboard, the strip under the password says so and the clear is tried again after 5, 10, 20 and 40 s, then every minute, until the copy is gone; what someone else copied meanwhile is left alone. Once the vault is closed, its passwords, identifiers and activity messages are no longer copied; text selected in a field with no vault open (login, app settings) is cleared after a fixed 30 s. History scrub targets only secrets registered through `IUser.RememberClipboardSecret` (the shared session service records auto-cleared copies); it does not reveal every stored password on each tick. The WPF client's copy shortcuts (Ctrl+Shift+L / Ctrl+Shift+P) use the same clipboard path and never paste; Ctrl+Shift+P, like the password's Copy and QR buttons, first commits an edit in progress, so it copies the stored password.
* **Service URL storage (Core)**: absolute URIs that are not `http`/`https` are refused (`ServiceUrlHelper`). Relative values may still be stored while typing; shell open re-validates.
* **Credential confirmation**: create vault, or save a username/passkey change, asks the user to re-type credentials (shared `CredentialsConfirmationViewModel`, which keeps the expected factors only as HMAC-SHA256 digests). Updates that change credentials require **old then new**. Vault **Delete** and opening **User Settings** require **old** credentials; the shared code guarantees the latter on every host, since User Settings cannot be created without the access that the prompt gives, good for one opening and for that vault only. Only what is typed answers, never the host that shows the prompt. **Export** does **not** re-prompt for credentials (they were already confirmed to open User Settings) but shows an explicit **plaintext warning** before writing JSON/CSV. Progressive entry **without rollback**, deliberately matching login: a mistype **intentionally poisons** the in-dialog sequence until Escape (not a dialog bug). Closing the dialog cancels the action; so does the end of the session (auto-logout), even if the host leaves the prompt on the screen. User Settings act only on the vault they opened on: an answer given after the session ended changes nothing. WPF passkey input uses `SecurePassword` through `PasswordBoxSecretInput` like login. Host-side intentionality / anti-mistype — not a crypto step-up; Core still allows writing `IUser.Username` / `IUser.Passkeys` without it. Details: [[WPF Client]].
* **Names chosen by others.** A vault file or a folder can have been named by somebody else: in a name or a path, characters that do not show, turn the text around or pile up accents are shown as their code (`[U+202E]`). Letters that look alike are not told apart, and right-to-left letters can still move the digits and signs next to them, or swap two names of a path.
* **Application log.** An error is logged with its type and code, plus the calls that led to it when nobody expected it, never with its message, which can hold a path or a name. On the MAUI client, a file takes about 5 MB, then nothing more, and is deleted at the first start after 14 days. On Windows, so are those of the WPF client: both write in the same folder.

## Password hygiene

* Strong generation: CSPRNG over a configurable alphabet. Leak-checked generation retries at most **five** candidates, then returns empty.
* Leak detection: two free, no-account **k-anonymity** providers (HIBP then XposedOrNot), then an optional machine-local HIBP Bloom filter (`.pkbf`). Only hash prefixes leave the device for the remote calls. Timeouts of a few seconds. Process-local cache of successful answers only. Order: HIBP → XposedOrNot → Bloom (if enabled and present) → fail-open. Filter path is **fixed by the host** (not in `config.json`): `pwned-ntlm.pkbf` next to the executable when that folder is writable, otherwise in the per-user app data folder (WPF); sidecar `<filter>.pkbf.ranges` for incremental updates. A Bloom **miss** is definitive "not leaked"; a **hit** is treated as leaked (false positives at the build-time quality target; default Balanced ~1 %, no false negatives). Quality preset (`LocalLeakDatabaseQuality` / `LeakFilterConfig.FalsePositiveRate`: Balanced / Strict / Paranoid) applies only on full build or rebuild; updates keep on-disk sizing. Enabling/disabling never deletes the file; only an explicit delete removes it (and the sidecar). Build / update / enable / delete from **App Settings** (`Ctrl+,`) in WPF, or `HibpBloomBuilder.RunAsync`. Auto-update interval is `LeakFilterConfig.AutoUpdateFrequency` days (app setting `LocalLeakDatabaseAutoUpdateFrequency`, default **7**; **0** = off): when offline use is enabled and an existing `.pkbf` + `.ranges` sidecar are present and older than that interval (by header `BuiltUtc`), the Windows clients refresh in the background at startup; it never starts a first full build, a missing sidecar skips the refresh while keeping the filter, and a corrupt `.pkbf` throws `HibpBloomCorruptException` (auto-update logs and skips — only an explicit Rebuild replaces it). If the UI continues a mid-close refresh in the background, the vault session (and owned clipboard) is ended first. Implementation: `Utils/LeakFilter/`. UX when closing mid-job: [[WPF Client]].
* Duplicate-password and password-update reminder alerts are local.

These leak-check HTTP calls are the **only** outbound network the application makes. The check is on by default for each account and can be turned off per account (`WarnIfPasswordLeaked`). **The alert scan never checks master passkeys online**: a hash prefix would narrow the passkey search for whoever holds the `.pku`, defeating the slow hash. They are checked against the offline filter only (`IPasswordFactory.PasswordLeakedOffline`), and so is any account password equal to a passkey; without a filter, no passkey leak check runs. The password generator is not covered: with **Check if leaked** on, it checks the text of its field online at every edit, like an account password, so never type or paste a master passkey there. The offline filter is **application-scoped** (shared by all vaults; not stored in the `.pku`).

## Android host (in progress)

The MAUI client is not released yet; its Android manifest is hardened from the start. App data is excluded from cloud backup and device-to-device transfer, cleartext traffic is refused and only the system certificate authorities are trusted, the launcher activity is the only exported component, and a touch that goes through another app's window is ignored, in the app as in its dialogs (tapjacking). One that covers only what is around the finger is not detected: from Android 12, the overlays of other apps, except the system's, are therefore hidden while the app is on screen, but an app that opens this one can still put a screen of its own over it. The app has two permissions, neither of which is asked to the user: `INTERNET` (online leak checks) and `HIDE_OVERLAY_WINDOWS` (tapjacking). Its windows refuse screenshots and recordings, the list of recent apps shows none of their content, and Android is given nothing of what is typed to keep. It is also asked to leave the fields out of autofill, which is only a hint: the menu of a field still offers it and, from Android 14, the system can too. Release builds are not debuggable. The application log is in the part of the private storage that Android never backs up, and what the app traces does not reach the system's log. An error that comes on the UI thread while no page is on screen, when the app starts for instance, or that Android's own code raises by itself, is still written there by Android, with its message: ordinary apps cannot read that log, but `adb` and a bug report can.

The vault will stay an ordinary `.pku` in a folder the user picks, the only one the app can reach. Core works on a private copy, as encrypted as the original, deleted when the vault closes; it stays when the folder could not be written, until it can be, and when the app is stopped, until its next start. The login lists the vaults whose changes are not in their folder: the user can send them again, or put them in another folder, and use that one from then on. Wherever the app is stopped, each `.pku` it leaves in the folder is a complete vault. See [[Vault Format]] for the way the folder is written, and [[Threat Model]] for a folder synced with other devices.

## Known limitations

These are conscious trade-offs:

* **Secrets in managed memory.** `Reveal()` still returns a .NET `string`, which is immutable and cannot be reliably zeroed before GC. An attacker who can read process memory or the OS swap file while the database is unlocked — especially during display, clipboard copy, QR encoding, or a save — may recover secrets. Consistent with "compromised host" out of scope.
* **Clipboard held by another program.** Nothing can clear the clipboard until that program lets go of it. The client goes on trying while it runs, and one last time as it exits; a copy still blocked then stays in the clipboard, as does one left by a process that was killed.
* **On-screen QR codes.** The secret is on the display until the window closes or `ShowPasswordDelay` elapses.
* **PBKDF2 rather than Argon2id.** Argon2 is not in the BCL; Core, Utils, Interfaces, Presentation, and WPF stay zero-dependency. Compensation: PBKDF2-HMAC-SHA-512 with 1,000,000 iterations. The sticky KDF header keeps the door open to a memory-hard KDF later if the policy is ever relaxed.
* **Import/export files** are plaintext by design for interoperability. When an export fails, the client deletes the file written in part, or says that it could not; stopped in the middle of an export, it leaves that file there without a word. JSON import **refuses** settings that would set `LogoutTimeout`, `CleaningClipboardTimeout`, or `ShowPasswordDelay` to `0` (`ImportExportError.SecurityTimeoutsDisabled`); those controls may still be disabled deliberately in the UI. Import also refuses a numeric setting or reminder delay out of its `Max*` bound on `ISettings` / `IAccount` (`ImportExportError.ValueOutOfRange`) and checks the whole file first: a refused import applies nothing. The setters enforce the same bounds; a vault file holding a value out of them is brought back within them at login.
* **Leak check fails open** when both remotes are unreachable **and** no offline Bloom filter is attached (absent or disabled via `LeakFilterConfig`). Residual risk without a local filter: a prolonged outage of *both* providers while a breached password stays unmarked. The two remote corpora are not identical, so a password known only to the provider that is down may be missed. When a filter *is* attached, Bloom hits may include false positives at the build-time quality target (default ~1 %).
* **Leak API response authenticity.** Successful HTTP 200 bodies are not authenticated beyond TLS. Empty HIBP ranges are not cached (fall through); a full Bloom build with zero hashes is refused. Residual MITM risk for forged non-empty "clean" answers remains (documented in repository `SECURITY.md`).
* **Unsigned offline Bloom (`.pkbf`).** Format checks only — no HMAC/signature. Local file replacement can induce false negatives; overlaps host compromise.
* **Offline Bloom filter size / freshness.** A full HIBP-derived `.pkbf` takes hours to build; size depends on quality (~2.4 / ~3.5 / ~4.7 GiB). Changing quality needs an explicit rebuild — `Update` never changes sizing. Updates are incremental (concurrent `If-None-Match` against the `.pkbf.ranges` sidecar; default parallelism 64). The sidecar is a cache bound to one committed filter state and is rejected when that no longer matches. With a non-zero `AutoUpdateFrequency`, the WPF host can refresh an existing file at startup when the sidecar is present and `BuiltUtc` is stale; absence of the file (or of the sidecar) never triggers an automatic first full download. A corrupt / unusable `.pkbf` on Update throws `HibpBloomCorruptException` (auto-update logs and skips) — only an explicit **Rebuild** replaces the file.
* **Unsealed activity-log tail.** An attacker with write access to the file can erase unsealed events (including their own failed logins) before the legitimate user logs in again. Sealed prefix + watermark still detect rollback of what was sealed.
* **No login-attempt rollback.** Raises the cost of interactive guessing at the expense of UX.
* **Two devices, two files** (MAUI client, in progress). Nothing is merged: a vault changed on two devices becomes two complete vaults in the folder, the second one named `… (conflict <date>).pku`. Two versions that differ by their activity log only become one, and the other's rows are dropped, a failed login included. Each save leaves a new document under the vault's name: a link or a version history that a cloud provider attached to the old one does not follow.
* **Older versions of the vault** (MAUI client, in progress). A conflict copy, a `(previous …)` or `.part` file that the folder refused to delete, and what a cloud provider keeps in its trash or its history open with the passkeys they were saved with: changing the passkeys or deleting the vault in the app does not reach them. Once a vault is closed, nothing tells the app that the file it opens next is an older copy that someone put back.
* **Compressed size leakage.** GZip-before-encrypt means ciphertext length tracks compressed plaintext size. Absolute lengths are already visible for any AEAD ciphertext; this is accepted for storage savings on structured data.
