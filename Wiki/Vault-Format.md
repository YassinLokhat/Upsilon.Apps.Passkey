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

GZip decompression uses a bounded copy; oversize or unexpected vault layout raises `CorruptedSourceException`. So does a damaged archive, and a `header`, `database` or `activity` entry that is missing or that is not what a session writes. Plaintext import files above the size cap return `ImportExportError.ImportFileTooLarge` (not an exception).

What a session writes stays within these limits, so the next one can read it: a write that would exceed them throws a `VaultFullException` (an `IOException`) and leaves the file as it was. `Save` stops earlier, at an archive of 64 MiB, and keeps the unsaved changes. The room above that is for what a session writes around its saves (the activity log and the unsaved changes). A full vault still opens and logs its user in, and saves again once its activity log is shorter (`ISettings.NumberOfMonthActivitiesToKeep`). Meanwhile, the changes recovered at login stay unsaved, and what does not fit (new unsaved changes, activities) stays in memory: closing the vault loses it. An activity takes 0.7 to 0.9 KB in the archive, so the log alone fills a vault at 75,000 to 100,000 activities.

## Atomic writes and locking

* File access is serialized through a re-entrant lock (`FileLocker`) so a save cannot collide with the session-timeout timer.
* Each entry update builds a complete replacement archive in memory, writes it to a sibling temp file (flushed with write-through), then `File.Move(overwrite)` swaps it onto the `.pku` path. Readers see either the previous intact archive or the new one — never a torn `ZipArchiveMode.Update` rewrite, and never trailing garbage when the archive shrinks. If the move still fails after retries, the write fails (no in-place rewrite of the live `.pku`) and the complete `.tmp` sibling is kept for recovery, unless the write only adds to the activity log or only removes the `autosave` entry.
* `Save` writes the `header` and the `database` and removes the `autosave` entry in **one** replace: after a crash the file holds either the previous `database` with its `autosave`, or the new one without any, never a `database` next to an `autosave` sealed with other passkeys. New passkeys take effect in the session only once that replace succeeds: a `Save` that fails before the replace keeps the current keys and the unsaved changes. An edit made on another thread during a `Save` is either in the saved `database` or still an unsaved change: it is never dropped. The activity log is written again after the replace. When the disk refuses only that write, `Save` succeeds and the entries stay pending. When another program has just replaced the file (`ExternalVaultReplacedException`), or its archive no longer opens, `Save` throws: what it wrote can no longer be read.
* The session handle is released only for that replace and reacquired immediately afterwards. If the replace succeeds but the file cannot be reopened, the write is done: the session reopens the file at its next use, provided it is still the one it wrote. The same goes for a vault file that could not be deleted. `Delete`, like a write, first checks that the file still has the length and the date that the session left: a file that another program put there is refused (`ExternalVaultReplacedException`) and stays. Otherwise, outside that window, the handle stays open with `FileShare.Read | FileShare.Delete`: other processes may read the file, but not write it. A sibling `<vault>.pku.lock` (`FileShare.None`) enforces the single-writer rule on Linux as well. `Delete` is required so the atomic `File.Move(overwrite)` can swap the sibling temp file into place.

### Deferred persistence

While a user is logged in, autosave and activity-log ZIP rewrites are coalesced with a short debounce (~500 ms) so a burst of field edits becomes a single disk write. Pending work is flushed on explicit `Save` and on `Close`; `FlushPendingChanges` writes it at once. When field edits are undone and nothing is left to save, the next of these writes removes the `autosave` entry. `Close` and `FlushPendingChanges` also wait for a deferred write that has already started, and `Close` for a `Save` or another `Close` running on another thread. `Close` does not wait for a login: a vault closed during one, or after one that failed, keeps its `autosave` entry for the next login, and its activity log is not sealed. Pre-login events still write immediately.

## A vault in a folder the user picked (MAUI client, in progress)

Android gives no path to the user's files, only the documents of a folder they picked, and no way to replace one of them in a single step. The vault is an ordinary `.pku` there. Core works on a private copy of it, as encrypted as the original, with its own lock and atomic writes as above. `GUI/Presentation/Vaults/` writes that copy back to the folder after each save and when the vault closes, then deletes it. Core, the format of the file and the WPF client know nothing of this. The shared part is written and tested; the Android side and the screens are still to come.

### What the folder holds during a write

A write never goes into a file that is already there. It creates a new one, reads it back, then swaps the names. `X` is the vault's name without its extension, the date is the local time of the write.

| Step | `X.pku` | `X (previous 2026-12-23 14-05-33).pku` | `X (new 2026-12-23 14-05-33).part` |
| ---- | ------- | -------------------------------------- | ---------------------------------- |
| Before | old, complete | | |
| New content being written | old, complete | | incomplete |
| Written and read back | old, complete | | new, complete |
| Between the two renames | | old, complete | new, complete |
| Swapped, then synced to the storage | new, complete | old, complete | |
| End | new, complete | | |

So every `.pku` that the app leaves in the folder is a complete vault at any instant, for whoever reads it: another app, a sync client, a PC. A write that was interrupted is finished or undone at the next start of the app, thanks to a small record kept next to the private copy. With a cloud provider, "read back" and "synced" concern what the provider holds on the device: only the provider knows when the file has reached the cloud.

To sort out by hand what an interrupted write left (app removed, folder copied to a PC), rename first, and delete nothing before the vault opens:

* `X.pku` is there: it is the vault. A `(previous …)` file is the version it replaced, or one that another device wrote at that very moment: open it before you delete it. A `.part` file is a write that did not end: if a copy of it opens once renamed to `.pku`, it holds the changes of the save it was written for, most often the last one.
* `X.pku` is missing: the app was stopped between the two renames. The most recent `.part` becomes the vault once renamed to `X.pku`; if it does not open, the `(previous …)` file does.
* `X (conflict 2026-12-23 14-05-33).pku` is another version of the vault, made on another device or on this one: open both, keep one.

### Comparing two versions

The app compares files without opening them.

* **A complete vault** has the entries that Core writes, each once (`header`, `database`, `activity`, with or without `autosave`), and nothing else. Each one has the length and the CRC-32 that the archive gives, within the limits above. A file cut at any byte is not complete: a ZIP archive ends with the list of its entries. Only Core can tell whether the entries are genuine.
* **The edits** are the SHA-256 of the name, length and content of each entry except `activity`. An encrypted entry changes completely at each save, while opening then closing a vault only adds rows to `activity`. Two versions with the same edits therefore hold the same data, and are never a conflict.
* **The activity log tells which version was made from which.** Core adds a row at each opening and at each save, encrypted with a key of its own, and copies the earlier rows as they are. A version that has the newest row of another one was made from it. The app keeps a part of that row (its longest run of letters and digits) when a session writes the folder, and looks for it there until the session ends. An older version that a sync client puts back does not have it, nor does a version that another device made from an older one: what the session saved is then put next to it.

The row can be missing from a version that does come from ours: Core encrypts a row again when the user marks it as reviewed, and all of them when it drops the oldest ones; it also removes the row of a change not saved yet when the same field changes again. The app then makes a conflict copy that was not needed. It does so too when the newest row proves nothing, because the version being replaced, or the one that was there before the vault went missing, may have it as well.

The log is no proof against someone who can write to the folder: an older vault that is given the newest log looks as if it was made from ours, and is left alone as such. The user is then told that their vault was changed elsewhere, not that it is older, and only while the session lasts. Whoever can do that can also delete the vault, or put back an older copy of it once it is closed.

### When the app starts again

What was not finished is settled at the next start of the app, or when the vault is opened again, in two steps. A session goes through the same two steps before each write. "old" is the version that was opened, "new" the one saved since on this device, "theirs" one that another device made from "old".

First, the write in progress, if the record tells of one:

| Interrupted | The folder holds | What is done |
| ----------- | ---------------- | ------------ |
| Before the new file is complete, or the file read back is not what was written | old, with or without an incomplete `.part` | The `.part` is deleted, then the versions are compared |
| Before the first rename | old and a complete `.part` | Same |
| Between the two renames | `(previous …)` and a complete `.part` | The `.part` takes the name; `(previous …)` is deleted |
| Same, and someone deleted `(previous …)`, or the vault itself before the first rename | a complete `.part` only | The `.part` takes the name: nothing tells a vault that was just deleted from one that the app had moved away, so it comes back, and the user is told unless they are opening it, or something stops the recovery right then |
| Between the two renames, and the storage damaged the `.part` | `(previous …)` and an incomplete `.part` | `(previous …)` takes its name back, the `.part` is deleted, then the versions are compared |
| After the second rename, and someone deleted the new version | `(previous …)` only | It takes its name back, then the versions are compared; the user is told as above |
| After the second rename | new or a version made from it, and `(previous …)` or not | `(previous …)` is deleted |
| First write of a new vault, or a vault put back | a complete `.part` only | The `.part` takes the name |
| Changed elsewhere just before the first rename | theirs, under the name `(previous …)` | It takes its name back, then the versions are compared |
| Another file takes the name between the two renames | theirs or a damaged file, `(previous …)` and the `.part` | The `.part` becomes a conflict copy, unless the other file has all of its data, and `(previous …)` is deleted. If the `.part` is not complete, `(previous …)` becomes that copy |
| Same, but no `(previous …)` holds old: someone deleted it, or that file took the name before the first rename | theirs or a damaged file, and a complete `.part` | The version of this device becomes a conflict copy, unless the other file has all of its data |
| Write of a conflict copy | the other version, and a complete `.part` or not | The `.part` takes the name of the conflict copy. If it is not complete, it is deleted, then the versions are compared |
| Someone deleted all of it | nothing, or an incomplete `.part` | The private copy is put back, even if the write only added activity rows |
| Any of these, and the private copy is lost | a complete `.part` that is alone, or has changes that the vault lacks | Never deleted: it takes the name it was written for if that is free, else that of a conflict copy |

When the app was giving the vault another name, the record tells the new one. The vault is the file with that name when it holds the version of the private copy or one made from it, or when nothing has the old name any more. Otherwise the vault still has the old name.

Then, the version of the folder and the private copy, when the session had written nothing yet but activity rows:

| The folder holds | The private copy has no change | The private copy has changes |
| ---------------- | ------------------------------ | ---------------------------- |
| old | Only its new activity rows are written, if any | Written |
| The same data as the private copy, with another activity log | | Nothing to write |
| old, with more activity rows: opened elsewhere, not changed | Left alone; the new activity rows of the private copy are dropped | Written; the rows added elsewhere are dropped |
| theirs, or any other vault that took the name, such as an old backup | Same | Left alone; the private copy goes next to it as a conflict copy |
| A file that is not a complete vault | Left alone; the private copy goes next to it as a conflict copy | Same |
| Nothing: deleted, moved or renamed elsewhere | Not put back | Put back |
| Nothing, and the vault is new | | Written |

And when it had:

| The folder holds | No change since the last write | Changes since the last write |
| ---------------- | ------------------------------ | ---------------------------- |
| The version written | Only its new activity rows are written, if any | Written |
| A version made from it: opened elsewhere, not changed | Left alone | Written; the rows added elsewhere are dropped |
| A version made from it: changed elsewhere | Left alone, and the user is told once while the session lasts | Left alone; the private copy goes next to it as a conflict copy |
| Any other version, or a file that is not a complete vault | Left alone; the private copy goes next to it as a conflict copy | Same |
| Nothing | Put back as long as the session lasts, its last write included. At the next start it is not, and the user is told | Put back |

When the folder does not answer, or its access was withdrawn, the private copy stays and is sent later. The user is told when it holds changes, and the vault does not open before they are sent: they would be missing from it. The login lists such vaults: the user can send them again, or put them in another folder. A username is looked up in the folder of the settings only, so the app then asks whether to use the new one from now on. Another version that was set aside stays in the first folder, and the user is told where it is. When it only holds activity rows nothing is said: the vault opens, and the session goes on from that copy to keep its rows, unless the log of the folder has changed meanwhile or an interrupted write still cannot be finished.

When the storage of the device damages the private copy, nobody can read it any more. The write in progress is still finished with what the folder holds. Then the user is told that the changes the folder did not have yet are lost, when the app starts, at the next opening that succeeds, or when they pick another folder for that copy, with the name of the conflict copy if there is one. The private copy is deleted after that. The vault of the folder opens as usual. One case goes without a word: a new vault that never reached its folder, since nothing tells its damaged copy from a creation that was interrupted.

A version is never merged into another. The app deletes a `.pku` only once it has proved that it is the version being replaced, or the one the user asked to delete; a complete version that nothing replaces, as far as the log tells, at worst gets another name. The user is told the end of that name, whether the file holds this device's version or the one from elsewhere. For the latter, the record notes the name before the file gets it: when the app is stopped right then, its next start tells it. Before the app deletes the version it replaced, at the end of a save or of a recovery, it looks one last time at that file and at the new one, already synced. A folder has no lock, though: what someone else writes over the old one between that look and its deletion goes with it, and what they write over the new one is only seen by the next write of the session, if there is one. When the folder refuses to delete a `(previous …)` file, the next write of the session tries once more. After the last one the file stays: it is a complete older version, for the user to delete.

Without a record (app reinstalled, another device), stray files are left alone, since another device may be writing. One exception: when `X.pku` is missing, the most recent `.part` that is a complete vault takes the name. The app reads the three newest ones at most.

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
