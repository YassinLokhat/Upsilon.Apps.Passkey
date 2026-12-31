# Security Policy

Upsilon.Apps.Passkey is a **local-only** password manager. There is no server, no
account, and no synchronization: every secret lives inside a single encrypted
`.pku` file, kept where the user chooses. Security is therefore the core feature
of this project, and this document describes exactly how the current
implementation protects data and how to report a problem.

## Supported Versions

Each component is versioned **independently** and may evolve at its own pace.
Security fixes are applied to the latest released version of each component only,
so please always upgrade to the most recent release before reporting an issue.
<!-- BEGIN:versions-summary -->At the time of writing, `Upsilon.Apps.Passkey.GUI.WPF`, `Upsilon.Apps.Passkey.Core`, `Upsilon.Apps.Passkey.Utils` and `Upsilon.Apps.Passkey.Interfaces` are on **2.1.x**. Each assembly is versioned independently and may diverge.<!-- END:versions-summary -->

Versions and dependency ranges are maintained in [`versions.json`](versions.json).

<!-- BEGIN:versions-supported-table -->
| Component (assembly)                  | Supported version | Supported          |
| ------------------------------------- | ----------------- | ------------------ |
| `Upsilon.Apps.Passkey.GUI.WPF` (app)  | 2.1.x             | :white_check_mark: |
| `Upsilon.Apps.Passkey.Core`           | 2.1.x             | :white_check_mark: |
| `Upsilon.Apps.Passkey.Utils`          | 2.1.x             | :white_check_mark: |
| `Upsilon.Apps.Passkey.Interfaces`     | 2.1.x             | :white_check_mark: |
<!-- END:versions-supported-table -->

Any version older than the latest release of a given component is not supported.

## Reporting a Vulnerability

**Please do not open a public GitHub issue for security vulnerabilities.**

Report vulnerabilities privately through either of the following channels:

- **GitHub Security Advisories** (preferred):
  1. Go to the repository's **Security** tab:
     <https://github.com/YassinLokhat/Upsilon.Apps.Passkey/security/advisories>
  2. Click **Report a vulnerability** and describe the issue.
- **Email**: <contact@yassinlokhat.com>

Please include, when possible:

- A description of the vulnerability and its impact.
- Step-by-step reproduction instructions or a proof of concept.
- The affected component and version (see the table above).
- Any suggested remediation.

What to expect:

- **Acknowledgement**: within 7 days.
- **Initial assessment**: within 14 days, including whether the report is
  accepted, needs more information, or is declined (with a rationale).
- **Fix and disclosure**: for accepted reports, a fix is prepared on a private
  branch and released as soon as reasonably possible. Coordinated disclosure is
  preferred; credit is given to reporters who wish to be acknowledged.

## Threat Model

**In scope**

- Confidentiality and integrity of the `.pku` database file at rest.
- Resistance to offline brute-force against the master passkeys.
- Friction against interactive (online) guessing during progressive login
  (no rollback of a wrong passkey; see "Progressive login without rollback").
- Tamper detection of stored data.
- Limiting exposure of secrets during an active session (auto-logout, clipboard
  cleaning).

**Out of scope**

- A compromised host (malware, keylogger, memory scraper, or an attacker with
  code execution on the machine while the database is unlocked).
- The security of the operating system, its clipboard, and its swap/hibernation
  files.
- Physical access to an unlocked, logged-in session.
- Plaintext files the user deliberately produces via **Import/Export** (see
  "Known Limitations").

## Security Design

All cryptography is implemented in `Utils/CryptographyCenter.cs` on top of
`System.Security.Cryptography` (the .NET BCL). **The project has a strict
zero-external-dependency policy for the `Core`, `Utils`, `Interfaces`,
`GUI/Presentation`, and WPF GUI projects**: no third-party cryptographic package
is used, which keeps the security-critical supply-chain attack surface minimal.
The .NET MAUI client (`GUI/MAUI`, in progress and not released) is the one
exception: the build lets it reference only the `Microsoft.Maui.*` packages it
lists by exact name (today `Microsoft.Maui.Controls`), and cryptography stays in
`Utils`. Every restore uses nuget.org as its only source and requires the
nuget.org repository signature (`nuget.config`); the MAUI client restores in
locked mode from committed lock files.

### Master passkeys (multi-factor "onion")

- A database is protected by an **ordered set of passkeys** (master passwords).
  All of them, **in the correct order**, are required to decrypt the data.
- The onion always starts with an **implicit first layer keyed by the username**:
  `GetHash(username)` (fast SHA-512, Base64 with `/` replaced by `-`) is pushed
  onto the stack before any stretched passkey. Changing the username therefore
  changes the ciphertext layout; it is not a secret factor on its own, but it is
  part of the key material used at rest.
- Each passkey is stretched with **PBKDF2-HMAC-SHA-512, 1,000,000 iterations**
  (64-byte output) before being used as key material (`GetSlowHash`). This far
  exceeds the OWASP baseline and makes offline guessing expensive. HMAC-SHA-512
  is used deliberately: its 64-bit arithmetic is markedly less efficient on the
  GPUs and ASICs an attacker would use for parallel guessing than the 32-bit
  operations of SHA-256.
- The PBKDF2 salt is a **random 128-bit value generated once when the database
  is created** and stored in the file's `header` entry. It is stable for the life
  of the file (required to reopen it) and unique per database, so two files never
  stretch the same passkey to the same key material — even with identical
  usernames and passkeys. A salt is not secret; storing it unencrypted is
  standard.
- **Crypto-agility**: the stretching parameters (algorithm, iterations, output
  length, salt) are recorded in an unencrypted `header` entry of the `.pku`
  file. A database is always reopened — and rewritten — with the **exact
  parameters stored in that header**. There is no automatic upgrade to
  `DefaultSlowHashParameters` on save today; the sticky header is what will let
  a future release migrate work factor or algorithm without breaking existing
  files. The header is not secret: lowering iterations in an *existing* file's
  header does not weaken already encrypted data (the wrong work factor simply
  yields the wrong key). What it *can* do is offer the user a **new** vault
  written under a trivial work factor. To block that, Open and every
  `GetSlowHash` call enforce a **KDF floor and ceiling** via
  `EnsureSufficientSlowHashParameters`: a known algorithm, iterations at least
  **600,000** (PBKDF2-HMAC-SHA-256) or **210,000** (PBKDF2-HMAC-SHA-512) — the
  OWASP Password Storage Cheat Sheet baselines — and at most **5,000,000**;
  output length between **32** and **128** bytes inclusive; and a Base64 salt
  of **16–64** bytes inclusive. Parameters outside that range raise
  `InsufficientKdfParametersException` and the file is refused (the ceiling
  blocks a forged header from demanding unbounded PBKDF2 work, allocation, or
  an oversized salt).
  New databases still use the stronger default of 1,000,000 PBKDF2-HMAC-SHA-512
  iterations.

### Symmetric encryption (data at rest)

- The `database` and `autosave` payloads are protected with a layered
  ("onion") scheme: **each passkey adds one authenticated AES-256-GCM layer**.
- For every layer, a fresh 32-byte key is derived with **HKDF-SHA256** from the
  passkey and a random 16-byte salt; a random 12-byte nonce and a 16-byte
  authentication tag are used. Each layer is binary
  `salt | nonce | tag | ciphertext`; **Base64 is applied once** to the finished
  onion, so intermediate layers do not inflate the next by ~4/3.
- AES-GCM is an **AEAD** cipher: any tampering with the ciphertext, nonce, or tag
  is detected and rejected on decryption.
- A final layer keyed with a fixed, public value lets the code distinguish
  "corrupted or foreign data" (`CorruptedSourceException`) from "valid data,
  wrong passkey" (`WrongPasswordException`).

### Asymmetric encryption (activity log)

- Key pairs are **RSA-4096**, exported as PEM.
- The audit/activity log uses a **hybrid** scheme: a random one-time AES key
  encrypts each record symmetrically, and that key is wrapped with
  **RSA-OAEP-SHA256**. This lets activity entries be written even when the full
  symmetric passkey set is not available (e.g. a failed login records an entry
  without anyone being logged in).

### Activity-log integrity (tamper-evidence)

Because entries must be writable **without being logged in**, writing relies on
the public key alone and therefore cannot be protected by a secret. Integrity is
instead provided by **sealing**, which makes tampering *detectable* on the next
login:

- On every save performed **while a user is logged in**, the whole current log
  is sealed: an **RSA-PSS-SHA256 signature** (made with the user's private key)
  is computed over a canonical payload of the sealed entry count, the activity
  log's public key, and the sealed entry ciphertexts. Verification only needs
  the public key.
- The number of sealed entries is anchored inside the **encrypted, AEAD-protected
  database** (`ActivitySealWatermark`). Since that store is tamper-proof, it lets
  the next login detect a **rollback/truncation** of the sealed entries, or a
  **stripped** signature.
- On login the log is verified against the private key: the stored public key
  must match the key pair in the database (defeats a **key substitution**), and
  the signature must be valid over the sealed entries (defeats **modification,
  forgery and reordering** of the sealed portion).
- Entries are encrypted with the public key stored in the log. When that key
  does not match the key pair in the database, login puts the vault's own
  public key back **before writing anything**, even if the login then fails,
  so the tampering alert and every later entry stay readable by the vault's
  owner only. Only entries written before the vault is unlocked (such as
  `DatabaseOpened` or failed logins) can have been encrypted with a substituted
  key (see "Known Limitations").
- An entry that cannot be read (it does not decrypt with the vault's private
  key, or its date cannot be read) is **never skipped or dropped**. Until the
  user reviews it, it shows at each login as an `ActivityLogTampered` row to
  review, dated to that login, and its stored ciphertext is kept unchanged,
  retention purges included. Once it is reviewed, the reviewed alert is stored
  in its place.
- If any check fails, login is **not** blocked; instead a reviewable
  `ActivityLogTampered` activity is recorded so the user is alerted. A log that
  cannot be loaded at all (for example one over the resource budgets) makes the
  opening or the login fail instead, and is left unsealed. So is the log of a
  vault closed during a login, or after one that failed: it may not have been
  checked yet.

### Storage format (`.pku`)

- A `.pku` file is a **ZIP archive** containing four entries: `header`,
  `database`, `autosave`, and `activity`. Unexpected entry names, more than
  four entries, archives larger than **72 MiB**, per-entry stored/decoded
  payloads above **128 MiB**, or a `header` above **4 KiB** are refused
  (`CorruptedSourceException`) so a forged file cannot zip-bomb the process. So
  is an activity log of more than **250,000** entries, or one that would exceed
  128 MiB once written again (JSON writes some characters in six). Plaintext
  import files are similarly capped at **64 MiB** (`ImportFileTooLarge`).
- What a session writes stays within these limits, so the next one can read it:
  a write that would exceed them fails with an `IOException` and leaves the file
  as it was. A `Save` stops earlier, at an archive of **64 MiB**, and keeps the
  unsaved changes. The room above that is for what a session writes around its
  saves (the activity log and the unsaved changes). A full vault still opens and
  logs its user in, and saves again once its activity log is shorter: the client
  names the setting that shortens it. Meanwhile, the changes recovered at login
  stay unsaved, and what does not fit stays in memory (new unsaved changes, and
  activities, failed logins included): closing the vault loses it.
- The `header` entry holds the sticky `KdfParameters` (algorithm, iterations,
  output length, salt). It is not passkey-encrypted — only the shared
  JSON → GZip → Base64 pipeline applies — because those values must be readable
  before any key can be derived.
- Each entry pipeline is: JSON serialize → GZip compress → Base64, then (for
  `database`/`autosave`) the symmetric onion encrypts that compressed payload.
  `database` and `autosave` are never written without a key: closing a vault
  drops its keys, and a write that comes after that is refused instead of
  storing the data compressed only.
  The `activity` entry skips the onion: its records are already protected
  individually with per-record RSA hybrid encryption before that shared
  compress/Base64 step. The activity envelope stores only seal metadata and the
  RSA public key — **not** a cleartext username (that would be readable without
  passkeys). Compressing **before** encryption is deliberate: GZip only
  shrinks structured plaintext, not high-entropy ciphertext.
- File access is serialized through a re-entrant lock (`FileLocker`) to prevent
  concurrent access races (e.g. a save colliding with the session-timeout timer).
- **Atomic ZIP commits**: each entry update builds a complete replacement archive
  in memory, writes it to a sibling temp file (flushed with write-through), then
  `File.Move(overwrite)` swaps it onto the `.pku` path. Readers therefore see
  either the previous intact archive or the new one — never a torn
  `ZipArchiveMode.Update` rewrite, and never trailing garbage when the archive
  shrinks. The session handle is released only for that replace and reacquired
  immediately afterwards. If `File.Move` still fails after retries (for example
  a sustained AV lock), the write **fails** and a complete sibling `.tmp` archive
  is left for recovery — the live `.pku` is not rewritten in place. A refused
  write that only adds to the activity log, or only removes the `autosave` entry,
  leaves no `.tmp`: the `.pku` already holds everything else. If the replace
  succeeds but the file cannot be reopened, the write is done: the session
  reopens the file at its next use, provided it is still the one it wrote. The
  same goes for a vault file that could not be deleted. `Delete` refuses a file
  that another program put in the vault's place, as every write does: it stays.
- **Save is one commit**: `Save` writes the `header` and `database` entries and
  removes the `autosave` entry in a single replace, and the session switches to
  newly derived passkeys only once that replace succeeds. A crash therefore
  never leaves a `database` sealed with new passkeys next to an `autosave`
  sealed with the previous ones, and a Save that fails before the replace
  keeps the current keys and the unsaved changes. An edit made on another
  thread during a Save is either in the saved `database` or still an unsaved
  change: it is never dropped. The activity log is written again after the
  replace. When the disk refuses only that write, the Save succeeds and the
  entries stay pending. When another program has just replaced the file, or its
  archive no longer opens, the Save fails: what it wrote can no longer be read.
  At login, an `autosave` the session cannot read (damaged, left sealed
  with other passkeys by an earlier version, or in a form this version does not
  read) is deleted instead of blocking the login, once a reviewable
  `AutoSaveDiscarded` activity is written (just before, in a full vault, which
  only has room for it afterwards).
- **Deferred persistence**: while a user is logged in, autosave and activity-log
  ZIP rewrites are coalesced with a short debounce (~500 ms) so a burst of field
  edits becomes a single disk write. Pending work is flushed on explicit `Save`
  and on `Close`. When field edits are undone and nothing is left to save, the
  next of these writes removes the `autosave` entry. `Close` also waits for a
  Save, a deferred write or another `Close` that has already started: once it
  returns, nothing is still writing to the vault. It does not wait for a login:
  nobody is logged in, and nothing can be saved, until one succeeds. A vault
  closed before that keeps its unsaved changes for the next login. Pre-login
  events (open, failed login) still write immediately so the audit trail survives
  a crash before the session starts.
  The `.pku` handle is held open for the whole session
  (`FileShare.Read | FileShare.Delete`), except during the brief atomic replace
  and after a refused reopen or deletion (see above); other processes may still
  open the file for reading, but not for writing.
  A sibling `<vault>.pku.lock` opened with `FileShare.None` enforces that
  single-writer rule on Linux as well (Unix share modes are advisory).
  `FileShare.Delete` is required so the atomic replace can swap the sibling temp
  file into place.

### Static analysis

- GitHub **CodeQL** runs on every push (any branch) and weekly. It is not a
  NuGet dependency of Core, Utils, or Interfaces; it runs on GitHub's
  infrastructure against a Release build of the production projects (unit tests
  are omitted from that compilation). Generated `bin`/`obj`/`*.g.cs` findings
  are filtered from the uploaded SARIF. The MAUI client is analyzed by its own
  job, once per platform (Android, Windows) under a separate category, with the
  C# generated from its XAML filtered too. Another job scans the GitHub Actions
  workflows themselves (code injection, untrusted checkout, excessive token
  permissions), so the release and wiki pipelines are covered too.
- CI also runs `dotnet list … package --vulnerable --include-transitive` on the
  Windows, Linux, and MAUI solutions after restore. Production libraries take no
  NuGet packages; the audit covers the MAUI client's `Microsoft.Maui.*` graph
  and the test package graphs, and fails the job when known vulnerabilities are
  reported.

### Randomness

- All security-relevant randomness uses the cryptographically secure
  `System.Security.Cryptography.RandomNumberGenerator` (keys, salts, nonces, and
  generated passwords via `RandomNumberGenerator.GetInt32`). `System.Random` is
  never used for secrets.

### In-memory hygiene

- **`IProtectedSecret` / `ISecretMemoryProtector`**: once a vault is unlocked,
  account passwords, password history, master passkeys, and the RSA private key
  are held through the protector injected at Create/Open. The Utils default
  (`SecretMemoryProtector` → `ProtectedSecret`) uses AES-256-GCM under a random,
  process-wide session key. Plaintext is produced only for the duration of
  `Reveal()` (display, copy, re-encrypt, or JSON persist into the `.pku` onion).
  `ToString()` never returns the secret (`***`), so a protected value cannot leak
  into logs or activity messages by accident. The session key never leaves RAM
  and dies with the process; a dump of the wrapped blobs after exit is worthless.
  Persistence still stores plaintext JSON **inside** the onion-encrypted
  `database` / `autosave` entries — in-memory wrapping is not a second at-rest
  scheme. Core depends only on the Interfaces ports; hosts may substitute another
  protector without changing Core.
- **Session undo/redo (`IEditHistory`)**: vault field edits, adds, and deletes
  are recorded in a process-memory stack (capped) for Undo/Redo within the same
  unlocked session. An entry holds the value its edit replaced and the new one;
  each validated password is an entry of its own. Entries reuse the same JSON
  shape as autosave `Change` payloads, so password and account blobs may be
  retained as plaintext strings in RAM until logout (same Reveal-into-JSON path as
  autosave). The stack is never written to the `.pku`, is cleared on `Close` /
  auto-logout, and must not surface Old/New values in UI labels, logs, or activity
  `FieldValue`. Master username and passkeys are excluded from the stack. See also
  "Known Limitations".
- `IDatabase.Login` takes a plain `string` passkey (there is no `SecureString`
  overload on the Core API). The WPF GUI keeps the typed secret in
  `PasswordBox.SecurePassword` and copies it out through the
  `PasswordBoxSecretInput` adapter (shared `ISecretInput` port): the unmanaged
  BSTR is zeroed in a `finally` block (`Marshal.ZeroFreeBSTR`) before
  `LoginAsync` runs on the managed copy. The shared `LoginViewModel` reads the
  control once and clears it before that call, even when the passkey cannot be
  used; while a passkey is being checked, the control is neither read nor
  cleared.
  The short-lived managed `string` passed to Core remains subject to the usual
  .NET GC limitations documented under "Known Limitations".
- On the MAUI client (in progress), a secret being typed is the text of an `Entry`: a
  managed `string`, which cannot be wiped. That is weaker than
  `PasswordBox.SecurePassword`, and MAUI has nothing better. The shared code reads it
  when it needs it, through the same `ISecretInput` port; it is never bound to a
  ViewModel. The login and the credentials prompt clear their field once it is read. The
  password of an account, and the passkeys of the settings or of a new user, stay in
  theirs while their screen is open. While the eye is held, the text can also be copied,
  and read by accessibility services. On Android, holding it only changes how the
  characters are drawn: for the keyboard, the field stays a password field. On Windows,
  the field is then a text box like another, with spell check and text prediction turned
  off, which Japanese and Chinese input methods may ignore.
- Owned sensitive buffers are wiped with `CryptographicOperations.ZeroMemory`
  after use: derived AES keys, per-layer UTF-8 password bytes used as HKDF IKM,
  PBKDF2 password/salt/output buffers in `GetSlowHash`, abandoned onion
  interlayer plaintext (and encrypt-side ciphertext scratch buffers), and
  `ProtectedSecret` unwrap buffers. Final decrypted UTF-8 `string` results and
  other managed password strings are not wiped (see Known Limitations).

### Progressive login without rollback (online brute-force friction)

- Logging in is **progressive**: each call to `IDatabase.Login` appends one
  stretched passkey to the in-memory onion stack and attempts decryption. There
  is **no rollback** of a wrong attempt. A mistyped passkey permanently
  poisons the current open session: every subsequent `Login` call keeps
  stacking on top of the bad layer, so even the correct remaining passkeys
  cannot recover the database until the session is closed and the file is
  reopened from scratch.
- That behaviour is intentional. Combined with the expensive PBKDF2 stretch on
  every attempt, it turns an interactive guessing loop into a high-friction
  path: each wrong guess both costs a full slow-hash and forces a full reopen
  (and a fresh stretch of every passkey entered so far) before the attacker can
  try again. It is a deliberate online anti-brute-force layer on top of the
  offline hardness of the onion encryption — not an accidental UX bug.
- The legitimate user who mistypes must close the database (or cancel the
  login UI, which ends the session) and start over. See also the matching note
  under "Known Limitations".

### Session protection

- **Auto-logout**: after a configurable inactivity timeout
  (`ISettings.LogoutTimeout`), the session is closed automatically and the
  database file handle is released. When the last write of the vault fails then,
  or at a logout, the vault is closed all the same, and the login says that its
  last changes may be lost (`LogoutEventArgs.Failure`).
- **Session timers**: auto-logout and the clipboard-history scrub use
  **wall-clock deadlines** in Core (`User`), so a suspended process does
  not freeze those countdowns: the first tick after resume ends an expired
  session. The visible clipboard is cleared by the shared clipboard service on
  its own delay timer; ending the session clears an owned clip at once, unless
  another program holds the clipboard. Opening a vault does not: what was copied
  before the login keeps its own delay.
- **App hidden, then back** (hosts whose system hides or stops apps: MAUI client,
  in progress): when the app leaves the screen, the shared `AppBackground` closes a
  QR code, resets a login that is not finished, commits a password still in its
  editor and writes the pending changes, encrypted, in the vault's autosave. Back
  after 30 s by default (0 to 300, app settings), the vault is locked before
  anything else happens; at least two minutes are left when the app itself opened a
  system picker. The time away is the longer of a steady clock and the time of day:
  setting the clock back does not shorten it, as long as the host gives a steady
  clock that also counts the device's sleep (`AppServices.Time`), as the Android one
  does. The vault is **not** locked while the app stays hidden, except by auto-logout
  when the system lets the app run, and it stays unlocked in memory until then. A
  question about unsaved changes that is still open at login is cancelled, and the
  changes are kept. What was opened before any login (a new vault being filled in, the
  generator, a question) closes on a return after the same delay, with what it holds;
  only a message stays, until it is read. A lock whose last write fails, or that cannot
  clear the clipboard, still closes the session, and the login says so. For the
  clipboard, it waits for the app to have the focus, without which Android does not let
  it see whose copy is there: the app tries again then, and only tells one that stays.
  Leaving also sends the vault to the user's folder, and the next start sends what an
  interrupted run could not. A copied secret whose delay has passed is cleared when the
  app gets the focus back, in case the timer slept with the device.
- **Clipboard cleaning**: passwords, identifiers and activity messages copied
  with the client's buttons and shortcuts, and whatever the user selects in its
  fields and lists and copies or cuts (Ctrl+C, Ctrl+X, the field's menu), are
  removed from the clipboard (and clipboard history) by the shared clipboard
  service, over the host's `IClipboardPlatform`, after a configurable delay
  (`ISettings.CleaningClipboardTimeout`). When the system refuses the clear,
  because another program holds the clipboard, the strip under the password says
  so and the clear is tried again after 5, 10, 20 and 40 seconds, then every
  minute, until the copy is gone; what someone else copied meanwhile is left
  alone. To tell the two apart, the clipboard service keeps a keyed digest of the
  copy (HMAC-SHA256), not its text. Once the vault is closed, its passwords,
  identifiers and activity messages are no longer copied: no setting would say
  when to clear them. Text selected in a field with no vault open (login, app
  settings) still is, and is cleared after a fixed 30 s
  (`ClipboardPolicy.NoVaultAutoClearAfter`). The WPF client handles Copy and Cut
  before WPF, whose own commands write the clipboard with no clear, and without the
  formats that keep a text out of the history. History scrub
  targets only secrets registered through `IUser.RememberClipboardSecret`
  (the shared session service records auto-cleared copies); it does not reveal
  every stored password on each tick. The WPF client's Ctrl+Shift+L /
  Ctrl+Shift+P shortcuts copy the selected identifier / password through the
  same clipboard path; they do not paste (no synthetic Ctrl+V). Ctrl+Shift+P,
  like the password's Copy and QR buttons, first commits an edit in progress,
  so what is copied or shown is the stored password.
- **Password generator copies**: every password the generator produces (the
  one shown when it opens, Regenerate, an option change) is copied at once
  through the same path. While a vault whose `CleaningClipboardTimeout` is
  above `0` is open, the copy is cleared after that vault's delay as read when
  the generation started; with no vault open (login screen), after a fixed
  30 s (`ClipboardPolicy.NoVaultAutoClearAfter`). The password shown on
  opening is copied when the window is first activated if it lands before;
  opening the generator therefore replaces the clipboard, and a password
  copied earlier can no longer be pasted into it straight away to be checked.
  The copy is skipped when the result lands after the session it was generated
  for changed (a vault closed or opened: nothing would clear it with the right
  delay) or once the generator is no longer the active window (it would
  replace what the user copied elsewhere). With a vault that never clears the
  clipboard, the generator copies only on **Copy**. With no vault open, **Copy**
  is cleared after the same 30 s. A copy that still waits for its clear is
  cleared on exit.
- **Service URL storage (Core)**: `IService.Url` refuses absolute URIs that are
  not `http`/`https` (same allowlist as import/`ServiceUrlHelper`). Relative
  values may still be stored while typing; shell open re-validates.
- **Service URL open**: the shared `ServiceViewModel` checks the
  URL, then WPF opens it through the OS shell (`UseShellExecute`). Only **absolute `http` and
  `https`** URIs are allowed (`ServiceUrlHelper`). `https` opens directly;
  `http` requires an explicit confirmation dialog. Local paths, UNC paths, and custom schemes are refused
  so an imported or typed value cannot invoke an unexpected protocol handler.
  Import stores only the same allowlisted schemes (others become `null`).
- **Credential confirmation**: before creating a vault, or before
  saving a change to username / ordered master passkeys, the client prompts
  the user to re-type those credentials (shared
  `CredentialsConfirmationViewModel`, which keeps the expected factors only as
  HMAC-SHA256 digests under a random key).
  On an update that changes credentials, the flow is **old credentials first**,
  then **new credentials**. The same **old credentials** prompt also runs before
  vault **Delete** and before opening **User Settings** (where plaintext Export
  lives). The shared code guarantees that last one on every host: User Settings
  cannot be created without the access that the prompt gives
  (`UserSettingsAccess`), good for one opening and for that vault only. A deletion
  names the vault that was confirmed: another one, opened meanwhile, is never
  deleted. Only what the user typed answers a prompt (`CredentialsPrompt`), never
  the host that shows it. Export itself does **not** re-prompt for credentials
  (they are already visible in that view) but shows an explicit **plaintext
  warning** before writing JSON/CSV. Entry is progressive
  (username, then each passkey) **without rollback**, deliberately matching
  progressive login: a mistype **intentionally poisons** the in-dialog sequence
  until Escape resets it (later correct
  factors cannot recover it — not a UX defect). Closing the dialog cancels the
  action. So does the end of the session (auto-logout), even if the host leaves
  the prompt on the screen: what is typed there afterwards confirms nothing. User
  settings act only on the vault they opened on, so an answer given after the
  session ended changes nothing. WPF passkey fields use `SecurePassword` through `PasswordBoxSecretInput`
  (BSTR wiped) like login. Typed factors are not
  retained in the ViewModel. This is a
  **host-side intentionality / anti-mistype control**, not a cryptographic
  step-up: Core still exposes writable `IUser.Username` / `IUser.Passkeys`, and
  an already-unlocked session can reveal the current passkeys in User settings.
  Physical access to an unlocked session remains out of scope (see Threat
  Model).

### Password hygiene features

- **Strong password generation** uses the CSPRNG over a configurable alphabet.
  When leak-checking is enabled, generation retries at most **five** candidates
  against the HIBP corpus and then gives up (returns empty) rather than hammering
  the remote service.
- **Leak detection** uses two free, no-account **k-anonymity** providers in
  order, then an optional machine-local Bloom filter. Primary: the Have I Been
  Pwned range API (`api.pwnedpasswords.com`) — only the first 5 characters of the
  NTLM hash are sent (`?mode=ntlm`). Failover: XposedOrNot's anonymous password API
  (`passwords.xposedornot.com`) — only the first 10 characters of a Keccak-512
  hash are sent (raw Keccak, not NIST SHA-3). The password itself never leaves
  the device. If **both** remote providers are unreachable and an offline HIBP
  Bloom filter (`.pkbf`) is enabled and present, that filter is consulted last:
  a **miss** means not leaked (no false negatives); a **hit** is treated as
  leaked (conservative — false positives possible at the filter's build-time
  target rate; default **Balanced** ~1 %). The filter file is
  `pwned-ntlm.pkbf` at a path fixed by the WPF client (next to the
  executable when that folder is writable, otherwise in the per-user app data
  folder; not stored in `config.json`); a sidecar
  `<filter>.pkbf.ranges` holds per-range
  ETags for incremental updates. If no offline filter is attached, the check
  **fails open** (reports "not leaked") so a network problem never blocks the
  user. These remote calls are the **only** outbound network traffic; the
  check is on by default and can be turned off per account
  (`WarnIfPasswordLeaked`). **The alert scan never checks master passkeys
  online**: for an attacker holding the `.pku`, a 5-character NTLM or
  10-character Keccak prefix would narrow the passkey search enough to defeat
  the slow hash. They are checked against the offline filter only
  (`IPasswordFactory.PasswordLeakedOffline`), and so is any account password
  equal to a passkey; without a filter no passkey leak check runs (the client
  reports the missing filter as a host security setting). The password
  generator is not covered: with **Check if leaked** on, it checks the text of
  its field online at every edit, like an account password, so never type or
  paste a master passkey there. Failed remote
  checks are **not** cached: only successful answers are kept in process
  (HIBP ranges by 5-character prefix, XON yes/no by 10-character prefix; both
  bounded, never persisted). Empty HIBP
  range bodies (HTTP 200 with no suffixes) are **not** cached and are treated
  like an unreachable provider so a truncated or forged empty response cannot
  pin "not leaked". A full Bloom build that inserts **zero** hashes is refused
  (no empty `.pkbf` published). Requests time out after a few seconds. The GUI
  and the alert scan use the
  asynchronous API so the UI thread is not blocked while waiting on the
  network. The UI does **not** surface a separate "could not verify" state: a
  transient failure is expected to succeed on a later attempt, and a lasting
  failure without a local filter means the machine is offline or both providers
  are down — cases where nagging the user that a check did not run is not
  actionable for a local-only tool. The offline filter is
  **application-scoped** (shared by all vaults on the machine): enabling or
  disabling it never deletes the `.pkbf`; only an explicit delete (App Settings
  or `LeakFilterConfig.TryDeleteFilterFile`) removes it, along with its
  sidecar and what an interrupted build left. Quality preset
  (`LeakFilterConfig.FalsePositiveRate`, app setting
  `LocalLeakDatabaseQuality` — `Balanced` / `Strict` / `Paranoid`) is applied
  only on a full build or rebuild; incremental updates keep the on-disk sizing.
  `LeakFilterConfig.AutoUpdateFrequency` (app setting
  `LocalLeakDatabaseAutoUpdateFrequency`, default **7** days; **0** = off)
  tells the WPF client to refresh an **existing** `.pkbf` in the background at
  startup when offline use is also enabled, the `.ranges` sidecar is present,
  and the filter header `BuiltUtc` is older than that interval; a missing file
  never triggers an automatic first build, a missing sidecar skips the
  refresh while keeping the filter, and a corrupt / unusable `.pkbf` throws
  `HibpBloomCorruptException` (logged and skipped — never a silent scratch
  rebuild). When the user closes the WPF client and lets a running refresh
  finish, no window stays on screen, the vault session ends and the owned
  clipboard is cleared at once, or within a minute after the program that holds
  it lets go: only the refresh goes on. A vault still being
  opened, unlocked or created at that moment closes as soon as that is done.
  Application logs still live under `%LocalAppData%\Passkey\logs` —
  that path is unrelated to the Bloom filter.
- **Duplicate-password** and **password-update reminder** alerts are computed locally.

### Names and logs

- **Names chosen by others**: somebody else can have named a vault file or a folder
  (a shared folder, a file received). In a name or a path, what does not show, turns
  the text around or piles up accents is shown as its code: `invoice[U+202E]ukp.pku`.
  The name itself is what still opens the file. Letters that look alike are not told
  apart, and right-to-left letters can still move the digits and signs next to them, or
  swap two names of a path.
- **Application log** (the daily files): an error is logged with its type and code,
  plus the calls that led to it when nobody expected it, never with its message, which
  can hold a path or a name. On the MAUI client, a file takes about 5 MB, then nothing
  more, and is deleted at the first start after 14 days. On Windows, so are those of the
  WPF client: both write in the same folder.

### Android host (MAUI, in progress)

The .NET MAUI client is not released yet. Its Android manifest is hardened from
the first version:

- **No backup, no device transfer**: `allowBackup="false"`, and the backup rules
  (Android 11 and earlier) and data extraction rules (Android 12 and later)
  exclude every app data domain, from cloud backup and device-to-device
  transfer alike.
- **HTTPS only**: cleartext traffic is refused, and only the system certificate
  authorities are trusted (user-installed CAs are not).
- **One exported component**: the launcher activity, with no `VIEW` or `SEND`
  intent filter. The profile-installer receiver that AndroidX exports is removed
  from the merged manifest. Release builds are not debuggable.
- **Tapjacking**: a touch that goes through another app's window is ignored, in the app's
  window as in the separate one that Android gives its dialogs. One that covers only
  what is around the finger, the text of a question for instance, is not detected. From
  Android 12, the overlays of other apps, except the system's, are therefore hidden while
  the app is on screen. An app that opens this one can still put a screen of its own
  over it.
- **No capture**: both windows refuse screenshots and recordings, and the list of recent
  apps shows neither. The list of a `Picker` and a native alert are windows of their own,
  which neither this nor the touch filter reaches: the app shows no secret in one. The
  keyboard is another app's window: with Android 11 or earlier, what is typed on it can
  be recorded on some devices.
- **Autofill**: the app asks Android to leave its fields out of it, which is only a
  hint. The menu of a field still offers it and, from Android 14, the system can call
  the service that the user chose as soon as a field has the focus. The service then
  learns which fields there are; it receives what was typed only if the user agrees to
  save it.
- **Nothing kept**: Android is given nothing to restore. What was typed is lost when it
  recreates the screen or ends the app, unless the vault has it.
- **Two permissions**, neither of which is asked to the user: `INTERNET`, for the online
  leak checks, and `HIDE_OVERLAY_WINDOWS`, against tapjacking. AndroidX also adds
  a signature-level permission of the app's own
  (`DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION`), which keeps the receivers it
  registers at run time private to the app.
- **Log**: its files are in the part of the app's private storage that Android never
  backs up, and what the app traces does not reach the system's log. An error that
  nobody expected is logged without its message, and the app goes on, its vault still
  open, as the WPF client does. One that comes back more than 20 times in 10 seconds, of
  the same type and from the same place, is not logged any more until it stops. Some end
  the app instead. One that leaves a thread other than the UI's is logged in the same
  way first. One that comes on the UI thread while no page is on screen, when the app
  starts for instance, or that Android's own code raises by itself, is also written by
  Android in the system's log, with its message, which can hold a path or a name:
  ordinary apps cannot read that log, but `adb` and a bug report can.
- **Dialogs**: one that closes is taken off the screen at once, even under another one or
  while the app is hidden. If it cannot be, all the dialogs go with their page; if that
  fails too, the app ends, without any report, since it may show a secret. A question
  ignores its buttons for the first half second, so that the second tap of a double tap
  does not answer it unread.

The vault will stay an ordinary `.pku` in a folder the user picks. The code that
reads and writes that folder is shared and tested (`GUI/Presentation/Vaults/`);
its Android side is still to be written:

- **Folder access only**: the app reaches the folders the user grants, and no
  other file. It asks for no storage permission, and gives back the access to a
  folder it no longer uses.
- **Private working copy**: Core needs a file path, so it works on a copy of the
  vault in the app's private storage, as encrypted as the original. The copy is
  deleted when the vault closes. It stays when the folder could not be written,
  until it can be, and when the app is stopped, until its next start. The login
  lists the vaults whose changes are not in their folder: the user can send them
  again, or put them in another folder, and use that one from then on. A small
  record beside the copy names the folder and the file. Uninstalling the app or
  clearing its data deletes the copy, with the changes that had not reached the
  folder. When the storage of the device damages it, the app tells the user that
  those changes are lost, deletes it, and opens the vault of the folder. Only the
  damaged copy of a new vault that never reached its folder goes without a word:
  nothing tells it from a creation that was interrupted.
- **Never half a vault**: a save writes a new file, reads it back, then swaps the
  names. Wherever the app is stopped, each `.pku` it leaves in the folder is a
  complete vault, and the next start finishes or undoes what was in progress. With
  a cloud provider, the app reads back what the provider holds on the device: only
  the provider knows when the file has reached the cloud. The
  [Vault Format](Wiki/Vault-Format.md) page describes each step.
- **Another version is never overwritten**: a vault changed elsewhere since it was
  read is left as it is, and this device's version goes next to it. The same goes
  for a folder that loses, during a session, what that session saved there. The user
  is told the name of the file that holds the version set aside, even when the app
  was stopped right then, or when this device's version now goes to another folder.
  When the other version was made from this device's, it stays alone, and the user
  is told as long as the session lasts (see "Known Limitations").
- **Forged files**: before Core opens a file of the folder, the app checks its list
  of entries, then their lengths and checksums, within Core's own size limits.

## Known Limitations

These are conscious trade-offs, documented for transparency:

- **Atomic ZIP replace under file locks**: on Windows, antivirus or indexers can
  hold the `.pku` briefly during the unlocked replace window. Retries usually
  succeed; if they do not, the write fails rather than rewriting the live file in
  place, and Save with it, unless only its last write of the activity log is
  refused. A complete sibling `.tmp` may remain for manual recovery.
- **Secrets in managed memory**: long-lived fields hold `IProtectedSecret`
  ciphertext (default Utils `ProtectedSecret`), not plaintext, which shrinks the
  window compared to keeping passwords as `string` for the whole session.
  `Reveal()` still returns a .NET
  `string`, which is immutable and cannot be reliably zeroed before garbage
  collection. An attacker able to read process memory or the OS swap file
  while the database is unlocked — especially during display, clipboard copy,
  QR encoding, or a save — may recover secrets. This is consistent with the
  "compromised host" out-of-scope item.
- **Undo/redo stack in RAM**: while a vault is unlocked, the session edit
  history can retain prior field values and full add/delete payloads (including
  passwords) as JSON strings, in addition to live `IProtectedSecret` fields and
  autosave. The stack is capped, session-only, and cleared on close; it is not
  a durable audit or recovery log.
- **Clipboard held by another program**: nothing can clear the clipboard until
  that program lets go of it. The client goes on trying while it runs, and one
  last time as it exits; a copy still blocked then stays in the clipboard, as does
  one left by a process that was killed. A program that read the clipboard before
  the clear keeps what it read.
- **On-screen QR codes**: identifiers and passwords can be shown as a QR code
  (generated in-process, no network). That puts the secret on the display until
  the window closes or the configured `ShowPasswordDelay` elapses.
  Anyone who can see or photograph the screen can capture it.
- **Password stretching algorithm**: the project uses PBKDF2 rather than a
  memory-hard KDF such as Argon2id, because Argon2 is not part of the .NET base
  class library and the project maintains a zero-external-dependency policy for
  Core, Utils, Interfaces, Presentation, and the WPF GUI. To compensate, it uses PBKDF2-HMAC-SHA-512 (more hostile to
  GPU/ASIC parallelism than SHA-256) with 1,000,000 iterations. The sticky KDF
  header (see "Crypto-agility") keeps the door open to adopting a memory-hard
  KDF later, pluggably, should the policy ever be relaxed.
- **Import/Export files**: CSV and JSON files produced by the Export feature (and
  consumed by Import) are **unencrypted plaintext** by design, for
  interoperability with other tools — **not** a substitute for backing up the
  encrypted `.pku`. The WPF client warns before writing an export. When one fails,
  it deletes the file written in part, or says that it could not; stopped in the
  middle of an export, it leaves that file there without a word. The `.csv` path
  uses JSON-encoded cells and covers services/accounts only; import accepts comma-
  or tab-delimited rows, while export writes tab-separated rows. `.json` also
  carries user settings. Users are responsible for protecting or deleting these
  files. JSON import **refuses** settings that would set
  `LogoutTimeout`, `CleaningClipboardTimeout`, or `ShowPasswordDelay` to `0`
  (`ImportExportError.SecurityTimeoutsDisabled`); those controls may still be
  disabled deliberately in the UI, where security alerts surface the risk.
  Import also refuses a numeric setting or reminder delay that is negative or
  above its `Max*` bound on `ISettings` / `IAccount`
  (`ImportExportError.ValueOutOfRange`), and a JSON file with a `null` in its
  settings or services (`ImportExportError.ImportFileDeserializationFailed`). It
  checks the whole file before changing the vault: a refused import applies
  nothing. The setters enforce
  the same bounds, and a vault file holding a value out of them is brought
  back within them at login (a negative value turns the feature off).
- **Leak check fails open**: if both Have I Been Pwned and XposedOrNot are
  unreachable (timeout, HTTP error, offline host) **and** no offline Bloom
  filter is attached (the `.pkbf` is absent, or disabled through
  `LeakFilterConfig` in the client's `config.json`),
  the check reports "not leaked" and the UI stays quiet. Failures are not
  cached, so a later successful reach of either API can still raise a leak
  alert. When an offline filter *is* attached, a Bloom **miss** is definitive
  "not leaked"; a Bloom **hit** is treated as leaked and may include false
  positives at the build-time quality target (default ~1 %; no false negatives).
  The residual risk without a local filter is a
  **prolonged** outage of *both* providers during which a password that *is* in
  a breach corpus remains unmarked until a check finally completes; that is
  accepted rather than adding an "unknown / unverified" UI state that the user
  cannot usefully act on while offline. The two remote corpora are not
  identical, so a password known only to one provider may be missed when that
  provider is the one that is down.
- **Leak API response authenticity**: successful HTTP bodies from HIBP and
  XposedOrNot are not authenticated beyond TLS. A network MITM that returns
  HTTP 200 with empty or forged content could under-report leaks. Empty HIBP
  ranges are not cached and fall through to XON/Bloom; a full Bloom build with
  zero inserted hashes is refused. Residual risk of a convincing forged
  non-empty "clean" answer remains accepted for this local-only tool (no
  certificate pinning).
- **Unsigned offline Bloom (`.pkbf`)**: the filter file
  has no cryptographic authenticity (format checks only). Whoever can replace
  it on disk can induce false negatives (Bloom miss ⇒ not leaked). That
  overlaps host compromise / local write access, which is out of scope for vault
  confidentiality; it is documented so operators do not treat `.pkbf` as a
  signed corpus.
- **Offline Bloom filter size / freshness**: building the full HIBP-derived
  `.pkbf` downloads every range (~1M prefixes), takes hours, and yields a file
  whose size depends on the quality preset (~2.4 GiB Balanced / ~3.5 GiB Strict
  / ~4.7 GiB Paranoid). Changing quality requires an explicit full rebuild;
  `HibpBloomBuildMode.Update` never changes bit-array sizing. It is a snapshot:
  new breaches appear in the live APIs first; update when you want the local
  file to catch up. An update is incremental — ranges are revalidated
  concurrently with `If-None-Match` against the ETags in the `.pkbf.ranges`
  sidecar (default parallelism 64) and only changed ranges are downloaded and
  folded in — so freshness costs minutes rather than another full build. A
  non-zero `AutoUpdateFrequency` can run that incremental refresh when the
  WPF client starts, if a `.pkbf` and sidecar already exist and `BuiltUtc` is older than
  the configured number of days; it never starts a first full build
  automatically, and a missing sidecar skips the refresh while keeping the
  filter. A corrupt / unusable `.pkbf` on Update throws
  `HibpBloomCorruptException` (auto-update logs and skips; App Settings surfaces
  the error) — only an explicit **Rebuild** replaces the file. The sidecar is a
  cache, never a source of truth: it is bound to one committed state of one
  filter file and is rejected whenever that no longer matches, because skipping
  a range whose bits are absent would mean reporting a leaked password as clean.
- **Unsealed activity-log tail**: the activity log is tamper-evident only for the
  portion sealed at the last login (see "Activity-log integrity"). Entries added
  since then — including events written while no one is logged in, such as failed
  logins — are **not** protected against deletion or alteration by an attacker
  with write access to the file, because writing them requires no secret. Such an
  attacker could erase the record of their own access before the legitimate user
  logs in again. Detecting this fully would require a trusted external log; it is
  out of scope for a purely local, offline tool. Everything sealed at the last
  login, however, remains tamper-evident, and a wholesale rollback of the sealed
  portion is detected via the watermark stored in the encrypted database.
- **Entries written before login**: with no secret available yet, they are
  encrypted with the public key stored in the log. Someone who replaced that
  key can read the entries written until the vault is next unlocked, such as
  opening the vault or a failed login, including the username entered and
  which passkey failed. That login reports the substitution and puts the
  vault's key back, and the vault shows each of those entries as an
  `ActivityLogTampered` row to review.
- **No login-attempt rollback**: a wrong passkey cannot be undone without closing
  and reopening the database (see "Progressive login without rollback"). This
  raises the cost of interactive guessing at the expense of UX: a legitimate
  mistype also requires a full restart of the login sequence.
- **Compressed size leakage**: `database`/`autosave` are GZip-compressed before
  encryption, so the ciphertext length tracks the compressed plaintext size.
  An observer of the `.pku` file can therefore infer approximate vault size and,
  in edge cases, rough compressibility of the JSON. Absolute lengths are already
  visible for any AEAD ciphertext; this trade-off is accepted for the storage
  savings on structured data.
- **Vault file names**: a vault file is named after the unsalted hash of its
  username, so file listings and cloud metadata reveal that hash. The files that
  the MAUI client (in progress) creates next to it start with the same name.
- **Two devices, two files** (MAUI client, in progress): the app does not merge. A
  vault changed on two devices becomes two complete vaults in the folder, the
  second one named `… (conflict <date>).pku`; the user opens both and keeps one.
  The app tells from the activity log which version was made from which. When the
  log cannot tell, it keeps both, so a conflict copy can turn out to be useless.
  The log is no proof against someone who can write to the folder: an older vault
  given the newest log passes for a version made from this device's. The user is
  told that the vault was changed elsewhere, not that it is older, and only as long
  as the session lasts.
- **Dropped activity rows** (MAUI client, in progress): opening a vault adds rows
  to its activity log. Two versions that differ by those rows only are not a
  conflict: one is kept, and the rows of the other are lost, a failed login on the
  other device included. No password, setting or other edit is.
- **A new document after each save** (MAUI client, in progress): Android cannot
  replace a document in one step, so each save leaves a new one under the vault's
  name. A link or a version history that a cloud provider attached to the old one
  does not follow.
- **Older versions of the vault** (MAUI client, in progress): a conflict copy, a
  `(previous …)` or `.part` file that the folder refused to delete, and what a cloud
  provider keeps in its trash or its history open with the passkeys they were saved
  with. Changing the passkeys or deleting the vault in the app does not reach them.
  And once a vault is closed, nothing tells the app that the file it opens next is
  an older copy that someone put back.

## Reporting Non-Security Bugs

For regular, non-security bugs and feature requests, please use the normal public
[GitHub issues](https://github.com/YassinLokhat/Upsilon.Apps.Passkey/issues).
