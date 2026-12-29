# FAQ

## Why does a typo on the credentials confirmation dialog force Escape?

Same deliberate rule as progressive login: a mistype **poisons** the in-dialog sequence until Escape resets it. Typing the remaining correct factors will not recover. That is intentional friction / consistency with login, not a dialog bug. Close the window / X to cancel the whole action. See [[WPF Client]] and [[Security]].

## Why does a typo force me to restart login?

Each `Login` call appends a stretched passkey to the in-memory onion. A wrong value is never undone, so later correct keys still fail until you `Close` and `Open` again. That is deliberate online brute-force friction on top of PBKDF2, not a bug. The WPF client uses Escape to drop the half-open session. See [[Security]] and [[Usage Cookbook]].

## Why does the login window clear my username after a few seconds?

That is the **login idle timeout** (`LoginIdleTimeoutSeconds` in `config.json`, default 5). While you type on the login screen, a countdown appears in the title bar; when it reaches zero, credentials and any half-open session are cleared. Setting it to **0** under **App Settings** (`Ctrl+,`) disables the idle clear (not recommended — half-typed factors can remain on screen indefinitely; a host security alert surfaces that risk). This is separate from the vault session auto-logout (`LogoutTimeout` minutes once logged in). See [[WPF Client]].

## Why is `Create` already logged in? Why can't I call `Login` after it?

`Create` builds a complete onion, writes the `.pku`, and returns a session whose `User` is already set. Extra `Login` calls would wrap **another** layer on a finished stack and fail. Use `Login` only after `Open`.

## Can I sync the vault with Dropbox / OneDrive / git?

The app does not sync. You can copy the `.pku` as a backup. Two machines must not write it at the same time: during a session the handle is held with `FileShare.Read | FileShare.Delete` plus a sibling `.pku.lock` (readers allowed; writers denied; `Delete` enables atomic replace). Conflict copies (`file (1).pku`) are not merged. This is not a multi-master database. When a sync client replaces the file of an open vault, the app does not write over it, does not delete it, and tells you: close the vault and open it again.

## The app says that my vault is full. What can I do?

A save stops at 64 MiB, so that the vault can still be opened. The activity log is what fills one. In **User settings**, tick **Limit activity history to the previous … months**, set a few months, then save: the same save shortens the log. Activities still to review are always kept, so review them first. Until then your changes stay in the open vault, and closing it can lose them; the login says so when it did. See [[Vault Format]].

## Is the CSV export really CSV?

The extension is `.csv`. **Export** writes **tab-separated** rows with each cell a **JSON string**. **Import** accepts the same shape with either **commas or tabs** as delimiters. Settings are not included. See [[Import Export]].

## Does leak checking send my password to the internet?

No. Only a hash prefix (k-anonymity): first 5 characters of NTLM to Have I Been Pwned (`?mode=ntlm`), or first 10 characters of Keccak-512 to XposedOrNot if HIBP is unreachable. The password never leaves the device. When both remotes fail, an optional local HIBP Bloom filter (`.pkbf`) may answer entirely offline. The check is on by default and can be turned off per account (`WarnIfPasswordLeaked`). The alert scan never checks your master passkeys online, only against the local `.pkbf` when one is set up; the password generator does check what you type or paste in it online, so never put a passkey there. Remote leak checks are the only outbound network calls in the product.

## The leak check said nothing. Is my password safe?

If both providers are down (or you are offline) **and** no offline Bloom filter is attached, the check **fails open** and reports "not leaked". When a filter *is* attached, a Bloom miss is definitive "not leaked"; a hit is treated as leaked (false positives at the build-time quality target; default Balanced ~1 %). Failures are not cached, so a later successful remote check can still raise an alert. There is no separate "unverified" UI state. Build or enable the filter under **App Settings** (`Ctrl+,`). See [[Security]].

## Does the offline leak database update itself?

Yes, on a schedule you control. Under **App Settings → Offline leak database**, set **auto-update frequency** (`LocalLeakDatabaseAutoUpdateFrequency` / `LeakFilterConfig.AutoUpdateFrequency`, default **7** days; **0** disables). At startup, if offline use is enabled, a `.pkbf` already exists (with its `.ranges` sidecar), and the filter’s header `BuiltUtc` is older than that many days, Passkey refreshes it in the background (incremental HIBP range revalidation). A missing file never triggers an automatic first build — that download is too large. If the sidecar is missing, auto-update is skipped and the existing `.pkbf` is kept; use **Rebuild** in App Settings to restore incremental updates. A corrupt `.pkbf` is not rebuilt automatically either — Update fails with `HibpBloomCorruptException` and auto-update logs/skips; use **Rebuild** to replace it. Changing **filter quality** (Balanced / Strict / Paranoid) also requires an explicit full rebuild — background updates keep the current sizing. Closing while a build/update is running: see [[WPF Client]].

## Why PBKDF2 instead of Argon2?

Argon2 is not part of the .NET base class library. Core, Utils, Interfaces, and the WPF GUI have a **zero NuGet** policy. Compensation: PBKDF2-HMAC-SHA-512 with 1,000,000 iterations, plus a sticky KDF header so a future release could adopt a memory-hard KDF without breaking old files. See [[Vault Format]].

## Can I use Core on Linux?

Yes. Build `Upsilon.Apps.Passkey.Linux.slnx` (Interfaces + Utils + Core + Presentation, with the Multiplateform and Presentation tests). You must implement `IClipboardManager`. There is no official Linux GUI. Both test suites run on that solution (and in Linux CI); the WPF host tests (`UnitTests/Windows`, Windows TFM) do not.

## Where is my vault file in the WPF app?

New users are created under **App Settings → Default database directory** (default `<exe>/raw`, or `%LocalAppData%\Passkey\raw` when the program's folder is not writable), as `{GetHash(username)}.pku`. You can decline that folder and pick another path in the save dialog. `GetHash` is fast SHA-512, Base64 with `/` replaced by `-`.

Opening by username alone (empty path, type username then Enter) resolves `{DefaultDatabaseDirectory}/{GetHash(username)}.pku` (same folder as new users). Prefer `Ctrl+O` or a command-line `.pku` path when the vault is elsewhere. Logs: `%LocalAppData%\Passkey\logs`.

## What happens if I change my username?

The username is part of the onion's implicit first layer (`GetHash(username)`). Changing it changes the ciphertext layout on the next `Save`. It is not a secret factor by itself. Hosts that name files from the username hash (the WPF client) may also need to rename the file — Core will not do that for you.

In the WPF client, saving a username or master-passkey change asks you to re-type the **old** credentials, then the **new** ones, before the save. Creating a vault asks for the **new** credentials once. Vault **Delete** and opening **User Settings** ask for the **old** credentials (after the usual Yes confirmations / save-pending). **Export** only shows a plaintext warning (no second credentials prompt). Closing that dialog cancels the action; it also closes, and the action is cancelled, when the session ends (auto-logout). Entry is progressive **without rollback**, like login: a mistype intentionally poisons the sequence until you press Escape to restart (not a bug). This is anti-mistype / intentionality, not a second login; the session is already unlocked. See [[WPF Client]] and [[Security]].

## Import failed because the service already exists. Can I merge?

No. Import refuses the whole file if any service name collides or is blank. Rename or delete the existing service, or edit the import file. See [[Import Export]].

## Is the activity log a secure audit that cannot be tampered with?

It is **tamper-evident** for the portion sealed at the last logged-in save (signature + watermark inside the encrypted database). The unsealed tail — including failed logins recorded while nobody is logged in — can be deleted by someone with write access to the file. Login is not blocked on a failed integrity check; you get `ActivityLogTampered` to review. See [[Alerts and Activity]] and [[Threat Model]].

## How do I report a security issue?

Privately: GitHub Security Advisories or contact@yassinlokhat.com. Never a public issue. SLAs and supported versions: [[Security]].
