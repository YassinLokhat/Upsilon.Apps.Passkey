# Vault Format

A `.pku` file is a **ZIP archive** with four entries. All cryptography is in `Utils/CryptographyCenter.cs` on top of `System.Security.Cryptography`.

## ZIP entries

| Entry | Passkey onion? | Contents |
| ----- | -------------- | -------- |
| `header` | No | Sticky `KdfParameters` (algorithm, iterations, output length, salt) |
| `database` | Yes | User, settings, services, accounts, activity-log seal watermark |
| `autosave` | Yes | Unsaved edits until `Save()` |
| `activity` | No onion; per-record RSA hybrid | Audit trail |

The `header` is not passkey-encrypted — only the shared JSON → GZip → Base64 pipeline applies — because those values must be readable **before** any key can be derived. A salt is not secret; storing it unencrypted is standard.

## Serialization pipeline

For `database` / `autosave`:

1. JSON serialize
2. GZip compress
3. Base64
4. Symmetric onion encrypts that compressed payload

These two entries are never written without a key. Closing a vault drops its keys: a write that comes after that is refused, never stored compressed only.

The `activity` entry skips the onion: records are already protected individually with per-record RSA hybrid encryption before the shared compress/Base64 step. The envelope itself holds seal metadata and the RSA public key only — **no cleartext username**, so a stolen `.pku` does not reveal the account name from this entry.

Compressing **before** encryption is deliberate: GZip shrinks structured plaintext, not high-entropy ciphertext. The trade-off is compressed size leakage (ciphertext length tracks approximate vault size) — documented under known limitations on [[Security]].

## Master passkeys (onion)

1. The onion always starts with an **implicit first layer keyed by the username**: `GetHash(username)` (fast SHA-512, Base64 with `/` replaced by `-`) is pushed onto the stack before any stretched passkey. Changing the username changes the ciphertext layout. It is not a secret factor on its own, but it is part of the key material used at rest.
2. Each passkey is stretched with **PBKDF2-HMAC-SHA-512, 1,000,000 iterations** (64-byte output) before use (`GetSlowHash`). HMAC-SHA-512's 64-bit arithmetic is less efficient on the GPUs/ASICs an attacker would use for parallel guessing than SHA-256.
3. The PBKDF2 salt is a **random 128-bit value generated once at Create** and stored in `header`. It is stable for the life of the file and unique per database, so two files never stretch the same passkey to the same key material — even with identical usernames and passkeys.
4. Each stretched passkey adds one **authenticated AES-256-GCM** layer. For every layer, a fresh 32-byte key is derived with **HKDF-SHA256** from the passkey and a random 16-byte salt; a random 12-byte nonce and a 16-byte tag are used. Binary layout per layer: `salt | nonce | tag | ciphertext`. **Base64 is applied once** to the finished onion so intermediate layers do not inflate the next by ~4/3.
5. A final layer keyed with a **fixed, public value** lets the code distinguish "corrupted or foreign data" (`CorruptedSourceException`) from "valid data, wrong passkey" (`WrongPasswordException`).

AES-GCM is AEAD: tampering with ciphertext, nonce, or tag is detected and rejected.

### Crypto-agility and the KDF floor

Stretching parameters are recorded in `header`. A database is always reopened — and rewritten — with the **exact parameters stored there**. There is no automatic upgrade to `DefaultSlowHashParameters` on save today.

Open and every `GetSlowHash` call enforce a **KDF floor and ceiling** via `EnsureSufficientSlowHashParameters`:

* A known algorithm (`Pbkdf2HmacSha256` or `Pbkdf2HmacSha512`)
* Iterations at least **600,000** (SHA-256) or **210,000** (SHA-512) — OWASP Password Storage Cheat Sheet baselines — and at most **5,000,000**
* Output length between **32** and **128** bytes inclusive
* A Base64 salt of **16–64** bytes inclusive

Parameters outside that range raise `InsufficientKdfParametersException` and the file is refused. The ceiling prevents a forged `header` from imposing unbounded PBKDF2 cost or an oversized salt. New databases still use the stronger default of 1,000,000 PBKDF2-HMAC-SHA-512 iterations.

Lowering iterations in an *existing* file's header does not weaken already encrypted data (the wrong work factor simply yields the wrong key). What it *can* do is offer the user a **new** vault written under a trivial work factor — that is what the floor blocks.

## Activity log encryption

Key pairs are **RSA-4096**, exported as PEM. The audit log uses a **hybrid** scheme: a random one-time AES key encrypts each record symmetrically, and that key is wrapped with **RSA-OAEP-SHA256**. Entries can be written even when the full symmetric passkey set is not available (for example a failed login). Integrity of that log is a separate story — see [[Alerts and Activity]] and [[Security]].

## Resource budgets (untrusted input)

Forged `.pku` / import files are local but untrusted. `ResourceBudgets` enforces:

| Limit | Value |
| ----- | ----- |
| Archive size | 72 MiB (64 MiB for a `Save`, see below) |
| Per-entry stored / decoded size | 128 MiB each (an activity log, once written again too: JSON writes some characters in six) |
| `header` size in the archive | 4 KiB |
| ZIP entry count / names | at most 4; only `header`, `database`, `autosave`, `activity` |
| Activity entries | 250,000 |
| Import JSON/CSV file size | 64 MiB |

GZip decompression uses a bounded copy; oversize or unexpected vault layout raises `CorruptedSourceException`. Plaintext import files above the size cap return `ImportExportError.ImportFileTooLarge` (not an exception).

What a session writes stays within these limits, so the next one can read it: a write that would exceed them throws an `IOException` and leaves the file as it was. `Save` stops earlier, at an archive of 64 MiB, and keeps the unsaved changes. The room above that is for what a session writes around its saves (the activity log and the unsaved changes). A full vault still opens and logs its user in, and saves again once its activity log is shorter (`ISettings.NumberOfMonthActivitiesToKeep`). Meanwhile, the changes recovered at login stay unsaved, and what does not fit (new unsaved changes, activities) stays in memory: closing the vault loses it. An activity takes 0.7 to 0.9 KB in the archive, so the log alone fills a vault at 75,000 to 100,000 activities.

## Atomic writes and locking

* File access is serialized through a re-entrant lock (`FileLocker`) so a save cannot collide with the session-timeout timer.
* Each entry update builds a complete replacement archive in memory, writes it to a sibling temp file (flushed with write-through), then `File.Move(overwrite)` swaps it onto the `.pku` path. Readers see either the previous intact archive or the new one — never a torn `ZipArchiveMode.Update` rewrite, and never trailing garbage when the archive shrinks. If the move still fails after retries, the write fails (no in-place rewrite of the live `.pku`) and the complete `.tmp` sibling is kept for recovery, unless the write only adds to the activity log or only removes the `autosave` entry.
* `Save` writes the `header` and the `database` and removes the `autosave` entry in **one** replace: after a crash the file holds either the previous `database` with its `autosave`, or the new one without any, never a `database` next to an `autosave` sealed with other passkeys. New passkeys take effect in the session only once that replace succeeds: a `Save` that fails before the replace keeps the current keys and the unsaved changes. An edit made on another thread during a `Save` is either in the saved `database` or still an unsaved change: it is never dropped. The activity log is written again after the replace. When the disk refuses only that write, `Save` succeeds and the entries stay pending. When another program has just replaced the file (`ExternalVaultReplacedException`), or its archive no longer opens, `Save` throws: what it wrote can no longer be read.
* The session handle is released only for that replace and reacquired immediately afterwards. If the replace succeeds but the file cannot be reopened, the write is done: the session reopens the file at its next use, provided it is still the one it wrote. The same goes for a vault file that could not be deleted. Otherwise, outside that window, the handle stays open with `FileShare.Read | FileShare.Delete`: other processes may read the file, but not write it. A sibling `<vault>.pku.lock` (`FileShare.None`) enforces the single-writer rule on Linux as well. `Delete` is required so the atomic `File.Move(overwrite)` can swap the sibling temp file into place.

### Deferred persistence

While a user is logged in, autosave and activity-log ZIP rewrites are coalesced with a short debounce (~500 ms) so a burst of field edits becomes a single disk write. Pending work is flushed on explicit `Save` and on `Close`; `FlushPendingChanges` writes it at once. When field edits are undone and nothing is left to save, the next of these writes removes the `autosave` entry. `Close` and `FlushPendingChanges` also wait for a deferred write that has already started, and `Close` for a `Save` or another `Close` running on another thread. `Close` does not wait for a login: a vault closed during one, or after one that failed, keeps its `autosave` entry for the next login, and its activity log is not sealed. Pre-login events still write immediately.

## Concrete scenario: crash during edits

1. The user changes an account password. That writes (debounced) into the `autosave` ZIP entry, not yet into `database`.
2. The process is killed before `Save()`.
3. The next successful login raises `AutoSaveDetected`. The host sets `AutoSaveMergeBehavior` on the event args:

| Value | Meaning |
| ----- | ------- |
| `MergeAndSaveThenRemoveAutoSaveFile` | Take autosave, persist as `database` and drop the autosave entry in the same replace (a failed or interrupted save keeps the entry; in a full vault, the changes are taken and stay unsaved) |
| `MergeWithoutSavingAndKeepAutoSaveFile` | Load autosave in memory, keep the ZIP entry |
| `DontMergeAndRemoveAutoSaveFile` | Discard unsaved work and drop autosave |
| `DontMergeAndKeepAutoSaveFile` | Ignore for now, keep the entry |

`Undefined` is the default before the handler chooses. The GUI should always set an explicit behaviour.

An `autosave` entry the session cannot read is deleted at login instead: a damaged one, one sealed with other passkeys (an earlier version could leave one when it was interrupted while saving new passkeys), or one in a form this version does not read (written by a newer version). `AutoSaveDetected` is not raised, and a reviewable `AutoSaveDiscarded` activity, written to the file before the entry is deleted (after it, in a full vault), records that its unsaved changes are lost.

**Ids shared by older vaults:** services and accounts used to take an id hashed from the service name, or from the account label and identifiers, so two items made alike could share one. Login gives every later holder an id derived from the shared one, before the autosave is replayed and again after each replayed change. The same vault always gets the same ids, so the changes kept in its autosave still find their item. The next `Save()` writes the new ids; activities already logged keep the shared one.

**Older clients and the autosave:** a saved `database` with a setting an older Core does not know (such as `ISettings.Accent`) still opens there; the field is ignored. A pending `autosave` is stricter: Core 2.0.0 refuses a settings change it does not know, so merging an autosave that holds an `Accent` change (an accent picked, then the process killed before `Save()`) throws `InvalidDataException` ("FieldName not valid") at login. Open the vault once with a current client to merge or discard that autosave first. A deletion that was undone is kept with the place its item had: an older Core ignores that place and puts the item at the end of its list, as a current one does with an autosave written without it.

## Related offline format (not part of `.pku`)

Leak checks may use a separate application-level HIBP Bloom filter (`.pkbf` + `.pkbf.ranges` sidecar) next to the app's `config.json` (`pwned-ntlm.pkbf` in the WPF host). That file is **not** inside the vault ZIP. See [[Security]] and [[WPF Client]].

Related API: [[Core API]], [[Usage Cookbook]].
