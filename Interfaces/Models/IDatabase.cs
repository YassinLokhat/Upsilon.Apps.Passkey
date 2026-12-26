using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Interfaces.Models
{
   /// <summary>
   /// Open vault session: progressive login, save, import/export, alerts.
   /// </summary>
   public interface IDatabase : IDisposable
   {
      string DatabaseFile { get; set; }

      /// <summary>
      /// The logged-in user. <see langword="null"/> until <see cref="Login"/>
      /// succeeds, in the <see cref="AutoSaveDetected"/> and
      /// <see cref="DatabaseSaved"/> handlers it calls too, and once the vault is
      /// closed.
      /// </summary>
      IUser? User { get; }

      /// <summary>
      /// In-session undo/redo for vault edits. Cleared on <see cref="Close"/>.
      /// </summary>
      IEditHistory EditHistory { get; }

      /// <summary>Seconds remaining before auto-logout; <see langword="null"/> when logged out.</summary>
      int? SessionLeftTime { get; }

      IEnumerable<IActivity>? Activities { get; }

      ISerializationCenter SerializationCenter { get; }

      ICryptographyCenter CryptographyCenter { get; }

      IPasswordFactory PasswordFactory { get; }

      IClipboardManager ClipboardManager { get; }

      ISecretMemoryProtector SecretMemoryProtector { get; }

      /// <summary>Latest Core alert snapshots keyed by <see cref="AlertKinds"/>.</summary>
      IReadOnlyDictionary<string, IReadOnlyList<IAlert>> CoreAlerts { get; }

      /// <summary>
      /// Raised once per alert kind after a scan publishes that kind's snapshot.
      /// May be raised from a worker thread; filter on <see cref="AlertsChangedEventArgs.Kind"/>.
      /// </summary>
      event EventHandler<AlertsChangedEventArgs>? CoreAlertsChanged;

      /// <summary>
      /// Raised once after a full Core alert scan finishes (all kinds published).
      /// Useful for tests and hosts that wait for scan completion.
      /// </summary>
      event EventHandler? CoreAlertsScanCompleted;

      event EventHandler<AutoSaveDetectedEventArgs>? AutoSaveDetected;

      event EventHandler? DatabaseSaved;

      /// <summary>
      /// Raised once the vault is closed, by <see cref="Close"/>, <see cref="Delete"/> or an
      /// auto-logout, with what kept its last changes from being written
      /// (<see cref="LogoutEventArgs.Failure"/>). An auto-logout raises it on a worker thread.
      /// </summary>
      event EventHandler<LogoutEventArgs>? DatabaseClosed;

      /// <summary>
      /// Append one passkey to the progressive login stack. There is no rollback:
      /// a wrong passkey poisons the session until <see cref="Close"/> (intentional
      /// anti-brute-force friction; see SECURITY.md).
      /// </summary>
      /// <returns>
      /// The user when login completes, or <see langword="null"/> for an incomplete
      /// onion or a wrong passkey (both caught internally).
      /// </returns>
      /// <exception cref="CorruptedSourceException">
      /// The database entry is corrupted or not a Passkey vault payload.
      /// </exception>
      /// <exception cref="InvalidOperationException">
      /// The vault is already unlocked, by a login or by its creation, or another
      /// login is running. This passkey is not added: the session, or that login,
      /// goes on.
      /// </exception>
      /// <remarks>
      /// Nothing can be saved until a login succeeds: closing the vault during one,
      /// or after one that threw, leaves its unsaved changes in the file for the
      /// next one. Throws, or returns <see langword="null"/>, when another thread
      /// closes the vault meanwhile. After any exception but the refusals above,
      /// close the vault and open it again.
      /// </remarks>
      IUser? Login(string passkey);

      /// <summary>
      /// Same as <see cref="Login"/> on a worker thread (PBKDF2 is too slow for the UI thread).
      /// </summary>
      /// <remarks>
      /// Events such as <see cref="AutoSaveDetected"/> are raised from that worker
      /// thread; UI handlers must marshal back.
      /// </remarks>
      Task<IUser?> LoginAsync(string passkey, CancellationToken cancellationToken = default);

      /// <summary>
      /// Persist the logged-in user. Throws <see cref="NullValueException"/> if not
      /// logged in, or when the vault closes first. When the vault cannot be
      /// written, or would exceed its size limit (<see cref="VaultFullException"/>),
      /// throws (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>)
      /// and keeps the unsaved changes.
      /// When another program has replaced the file
      /// (<see cref="ExternalVaultReplacedException"/>), or when its archive no
      /// longer opens (<see cref="InvalidDataException"/>,
      /// <see cref="CorruptedSourceException"/>), throws too: the changes are kept,
      /// unless this save had just written them to that file. Throws
      /// <see cref="InvalidOperationException"/> when another thread changes the
      /// username or the passkeys meanwhile. Any other edit made on another thread
      /// during a save is either saved or still unsaved.
      /// </summary>
      void Save();

      /// <summary>
      /// Same as <see cref="Save"/> on a worker thread.
      /// </summary>
      /// <remarks>
      /// <see cref="DatabaseSaved"/> and Core alert events are raised from that thread.
      /// </remarks>
      Task SaveAsync(CancellationToken cancellationToken = default);

      /// <summary>
      /// Re-runs the alert scan without persisting the vault (e.g. after
      /// app-level security settings change while a session is open).
      /// </summary>
      void RefreshAlerts();

      /// <summary>
      /// Writes debounced autosave and activity entries to the vault file now,
      /// without saving the user or sealing the activity log. Returns once they
      /// are in the file, even when a deferred write had already started, or
      /// throws when they cannot be written. A <see cref="Save"/> running on
      /// another thread is not waited for. Lets a host copy a complete file (e.g.
      /// before the OS may kill a backgrounded app). No-op when not logged in.
      /// </summary>
      void FlushPendingChanges();

      /// <summary>
      /// Delete the vault file and end the session. Throws <see cref="NullValueException"/>
      /// if not logged in. Waits for a <see cref="Save"/> running on another thread.
      /// When the file cannot be deleted, throws
      /// (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>) and
      /// leaves the session open, with its unsaved changes. Same when another program
      /// has replaced the file (<see cref="ExternalVaultReplacedException"/>): theirs is
      /// left alone.
      /// </summary>
      void Delete();

      /// <summary>
      /// End the session. Unsaved changes stay in the vault file, for the next login
      /// (see <see cref="AutoSaveDetected"/>). Waits for a <see cref="Save"/> running
      /// on another thread, but not for a <see cref="Login"/>. When the last write
      /// fails, throws once the vault is closed and <see cref="DatabaseClosed"/> has told
      /// it (<see cref="LogoutEventArgs.Failure"/>). When another thread is already
      /// closing the vault, only waits until nothing is left to write: that thread is
      /// the one that gets a failure, and it may raise <see cref="DatabaseClosed"/>
      /// after this returns. No effect on a closed vault.
      /// </summary>
      void Close();

      bool HasChanged(string itemId);

      bool HasChanged(string itemId, string fieldName);

      /// <summary>
      /// Import from <c>.json</c> or <c>.csv</c> (comma- or tab-delimited). Requires a logged-in user.
      /// </summary>
      /// <returns><see cref="ImportExportError.None"/> on success; otherwise the failure reason.</returns>
      ImportExportError ImportFromFile(string filePath);

      Task<ImportExportError> ImportFromFileAsync(string filePath, CancellationToken cancellationToken = default);

      /// <summary>
      /// Import from a stream. <paramref name="formatExtension"/> is <c>.json</c> or <c>.csv</c>
      /// (including the leading dot). Prefer this on Android SAF to avoid a plaintext temp file.
      /// </summary>
      ImportExportError ImportFromStream(Stream stream, string formatExtension);

      Task<ImportExportError> ImportFromStreamAsync(Stream stream, string formatExtension, CancellationToken cancellationToken = default);

      /// <summary>
      /// Export to <c>.json</c> or <c>.csv</c>. Files are plaintext — see SECURITY.md.
      /// </summary>
      /// <returns><see cref="ImportExportError.None"/> on success; otherwise the failure reason.</returns>
      ImportExportError ExportToFile(string filePath);

      Task<ImportExportError> ExportToFileAsync(string filePath, CancellationToken cancellationToken = default);

      /// <summary>
      /// Export plaintext JSON/CSV to a stream. <paramref name="formatExtension"/> is <c>.json</c> or <c>.csv</c>.
      /// </summary>
      ImportExportError ExportToStream(Stream stream, string formatExtension);

      Task<ImportExportError> ExportToStreamAsync(Stream stream, string formatExtension, CancellationToken cancellationToken = default);
   }
}
