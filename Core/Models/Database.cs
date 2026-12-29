using System.Security.Cryptography;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Events;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Models
{
   /// <summary>
   /// Vault implementation: a ZIP <c>.pku</c> with onion-encrypted user data,
   /// an autosave entry, a sealed activity log, and a sticky KDF header.
   /// Create with <see cref="Create"/> / <see cref="Open"/>; do not construct
   /// directly. After <see cref="Create"/> the user is already logged in —
   /// do not call <see cref="Login"/> again on that instance.
   /// </summary>
   public sealed partial class Database : IDatabase
   {
      public string DatabaseFile { get; set; }

      IUser? IDatabase.User => _loggedInUser;
      IEditHistory IDatabase.EditHistory => EditHistory;
      int? IDatabase.SessionLeftTime => _loggedInUser?.SessionLeftTime;

      IEnumerable<IActivity>? IDatabase.Activities => Get(ActivityCenter.GetActivitiesOrdered());

      public ICryptographyCenter CryptographyCenter { get; private set; }
      public ISerializationCenter SerializationCenter { get; private set; }
      public IPasswordFactory PasswordFactory { get; private set; }
      public IClipboardManager ClipboardManager { get; private set; }
      public ISecretMemoryProtector SecretMemoryProtector { get; private set; }
      internal EditHistory EditHistory { get; private set; }

      public event EventHandler<AutoSaveDetectedEventArgs>? AutoSaveDetected;
      public event EventHandler? DatabaseSaved;
      public event EventHandler<LogoutEventArgs>? DatabaseClosed;

      public void Delete()
      {
         lock (_sessionGate)
         {
            if (_loggedInUser is null)
            {
               throw new NullValueException(nameof(User));
            }

            // First: when the file cannot be deleted, the session goes on, with
            // its pending changes. Once deleted, the file is released: a late
            // timer cannot write it again.
            FileLocker.Delete();
            _isDeleted = true;

            // A save that waited for the deletion finds no user, as after any
            // close. Close, below, ends the rest of the session.
            _logOut_NoLock();
         }

         Close(logCloseEvent: false, loginTimeoutReached: false);
      }

      public void Dispose() => Close(logCloseEvent: true, loginTimeoutReached: false);

      public void Save()
      {
         if (_loggedInUser is null)
         {
            throw new NullValueException(nameof(User));
         }

         _save(logSaveEvent: true);
      }

      public void RefreshAlerts() => _queueAlertScan();

      public void FlushPendingChanges()
      {
         if (_loggedInUser is null)
         {
            return;
         }

         AutoSave.Flush();
         ActivityCenter.FlushPending();
      }

      public IUser? Login(string passkey)
      {
         // One at a time, and none once the vault is unlocked: this passkey would join those
         // of the session, the next save would seal the vault with it, and nobody could open
         // it again.
         if (Interlocked.Exchange(ref _isLoggingIn, 1) != 0)
         {
            throw new InvalidOperationException("Another login is running.");
         }

         try
         {
            return User is null
               ? _loginAlone(passkey)
               : throw new InvalidOperationException("The vault is already unlocked.");
         }
         finally
         {
            Volatile.Write(ref _isLoggingIn, 0);
         }
      }

      private User? _loginAlone(string passkey)
      {
         bool hasSucceeded = false;

         try
         {
            _login(passkey);
            hasSucceeded = true;
         }
         finally
         {
            _endLogin(hasSucceeded);
         }

         if (_loggedInUser is not { } user)
         {
            return null;
         }

         _queueAlertScan();

         user.ResetTimer();

         return user;
      }

      // Progressive onion login: each call appends a stretched passkey and never
      // rolls back on failure. A wrong attempt poisons the stack until Close/Open,
      // which is deliberate online brute-force friction (see SECURITY.md).
      private void _login(string passkey)
      {
         Passkeys = [.. Passkeys, CryptographyCenter.GetSlowHash(passkey, _slowHashParameters)];

         try
         {
            _beginSession(FileLocker.Open<User>(DatabaseFileEntry, Passkeys));
         }
         catch (WrongPasswordException passwordException)
         {
            ActivityCenter.AddActivity(itemId: string.Empty,
               username: Username,
               serviceName: null,
               accountName: null,
               fieldName: nameof(passwordException.PasswordLevel),
               fieldValue: $"{passwordException.PasswordLevel}",
               parentName: null,
               eventType: ActivityEventType.LoginFailed,
               needsReview: true);
         }
         catch (IncompleteOnionException)
         {
            // More passkeys still required — not a LoginFailed.
         }
         // CorruptedSourceException and other failures propagate to the GUI.

         if (User is { } user)
         {
            user.Host = this;

            // Entries are encrypted with the log's public key: put the vault's own
            // key back first, so that no entry written from here on, the alert
            // below included, uses a substituted key, even when this login fails.
            bool publicKeyRestored = ActivityCenter.RestoreTrustedPublicKey();

            // A vault written by another build, or by hand, can hold settings
            // out of their bounds: bring them back before anything reads them.
            user.NormalizeSettings();

            // Services or accounts made alike by an earlier version can share
            // an id: split them before anything looks one up, the same way at
            // every login, so autosaved changes still find their item.
            user.EnsureUniqueItemIds();

            ActivityCenter.LoadStringActivities(Username);

            // Assert the log's sealed portion is intact now that the private key
            // (the verification anchor) is available. On failure we record a
            // reviewable activity rather than blocking access, so the user is
            // alerted while still being able to log in. A key that had to be
            // put back is a failure too.
            if (!ActivityCenter.VerifyIntegrity() || publicKeyRestored)
            {
               ActivityCenter.AddActivity(itemId: string.Empty,
                  username: Username,
                  serviceName: null,
                  accountName: null,
                  fieldName: null,
                  fieldValue: null,
                  parentName: null,
                  eventType: ActivityEventType.ActivityLogTampered,
                  needsReview: true);
            }

            ActivityCenter.AddActivity(itemId: string.Empty,
               username: Username,
               serviceName: null,
               accountName: null,
               fieldName: null,
               fieldValue: null,
               parentName: null,
               eventType: ActivityEventType.UserLoggedIn,
               needsReview: false);

            if (FileLocker.Exists(AutoSaveFileEntry))
            {
               if (_tryOpenAutoSave() is { } autoSave)
               {
                  AutoSave.Dispose();
                  AutoSave = autoSave;
                  AutoSave.Host = this;

                  AutoSaveDetectedEventArgs eventArg = new();
                  AutoSaveDetected?.Invoke(this, eventArg);
                  _handleAutoSave(eventArg.MergeBehavior);
               }
               else
               {
                  // This session cannot read it: drop it, and leave a
                  // reviewable trace of the unsaved changes lost with it. The
                  // trace reaches the file first, so a crash in between
                  // cannot lose both. A full vault only has room for it once
                  // the entry is gone.
                  ActivityCenter.AddActivity(itemId: string.Empty,
                     username: Username,
                     serviceName: null,
                     accountName: null,
                     fieldName: null,
                     fieldValue: null,
                     parentName: null,
                     eventType: ActivityEventType.AutoSaveDiscarded,
                     needsReview: true);
                  _ = _writeIfRoom(ActivityCenter.FlushPending);
                  FileLocker.Delete(AutoSaveFileEntry);
                  _ = _writeIfRoom(ActivityCenter.FlushPending);
               }
            }
         }
      }

      public void Close() => Dispose();

      /// <summary>
      /// Opens the autosave entry with the session's keys, or returns
      /// <see langword="null"/> when this session cannot read it: an entry
      /// sealed with other passkeys (left by a save of an earlier version
      /// interrupted after it wrote the database with new passkeys), a damaged
      /// one, or one in a form this version does not read.
      /// </summary>
      private AutoSave? _tryOpenAutoSave()
      {
         try
         {
            return FileLocker.Open<AutoSave>(AutoSaveFileEntry, Passkeys);
         }
         catch (Exception ex) when (ex is WrongPasswordException
            or IncompleteOnionException
            or CorruptedSourceException)
         {
            return null;
         }
      }

      public bool HasChanged(string itemId) => AutoSave.Any(itemId);

      public bool HasChanged(string itemId, string fieldName) => AutoSave.Any(itemId, fieldName);

      internal User? User { get; private set; }
      internal AutoSave AutoSave { get; private set; }
      internal ActivityCenter ActivityCenter { get; private set; }

      internal string Username { get; private set; }
      internal string[] Passkeys { get; private set; }

      // ZIP entry names inside a .pku. The header is unencrypted (KDF params);
      // database and autosave are onion-encrypted; activity records are RSA-hybrid.
      internal readonly string HeaderFileEntry = "header";
      internal readonly string DatabaseFileEntry = "database";
      internal readonly string AutoSaveFileEntry = "autosave";
      internal readonly string ActivityFileEntry = "activity";
      internal FileLocker FileLocker { get; private set; }

      // The key-derivation parameters governing how this file's passkeys are
      // stretched, including its random per-database salt. Taken from the crypto
      // center when the database is created (which mints the salt), then read
      // back from the header whenever it is reopened. A file keeps the parameters
      // and salt it was created with.
      private readonly KdfParameters _slowHashParameters;

      private Database(ICryptographyCenter cryptographicCenter,
         ISerializationCenter serializationCenter,
         IPasswordFactory passwordFactory,
         IClipboardManager clipboardManager,
         ISecretMemoryProtector secretMemoryProtector,
         string databaseFile,
         FileMode fileMode,
         string username,
         string publicKey = "",
         IEnumerable<string>? passkeys = null)
      {
         DatabaseFile = databaseFile;

         CryptographyCenter = cryptographicCenter;
         SerializationCenter = serializationCenter;
         PasswordFactory = passwordFactory;
         ClipboardManager = clipboardManager;
         SecretMemoryProtector = secretMemoryProtector;

         Username = username;

         AutoSave = new()
         {
            Host = this,
         };

         EditHistory = new()
         {
            Host = this,
         };

         FileLocker = new(cryptographicCenter, serializationCenter, databaseFile, fileMode);

         try
         {
            // New databases adopt the crypto center's current parameters; opened
            // databases read the salt and work factor from the header entry.
            _slowHashParameters = fileMode == FileMode.Create
               ? CryptographyCenter.DefaultSlowHashParameters
               : FileLocker.Open<KdfParameters>(HeaderFileEntry);

            if (_slowHashParameters.Salt is null)
            {
               throw new CorruptedSourceException("The header of the vault has no salt.");
            }

            CryptographyCenter.EnsureSufficientSlowHashParameters(_slowHashParameters);

            Passkeys = [CryptographyCenter.GetHash(username)];

            if (passkeys is not null)
            {
               Passkeys = [.. Passkeys, .. passkeys.Select(x => CryptographyCenter.GetSlowHash(x, _slowHashParameters))];
            }

            ActivityCenter = fileMode == FileMode.Create
               ? new()
               {
                  PublicKey = publicKey,
               }
               : FileLocker.Open<ActivityCenter>(ActivityFileEntry);

            ActivityCenter.EnsureWithinBudget();
         }
         catch
         {
            // Constructor failed after taking the file lock: release it so the
            // caller can retry or inspect the .pku without a sharing violation.
            FileLocker.Dispose();
            throw;
         }

         ActivityCenter.Host = this;
      }

      /// <summary>
      /// Creates a new <c>.pku</c> file, mints an RSA-4096 key pair, stretches
      /// every passkey, writes the vault, and returns an already-logged-in
      /// database. <paramref name="databaseFile"/> must not already exist. When the
      /// creation fails, the file and its lock are released.
      /// Prefer <see cref="CreateAsync"/> from a UI thread.
      /// </summary>
      public static IDatabase Create(ICryptographyCenter cryptographicCenter,
         ISerializationCenter serializationCenter,
         IPasswordFactory passwordFactory,
         IClipboardManager clipboardManager,
         ISecretMemoryProtector secretMemoryProtector,
         string databaseFile,
         string username,
         IEnumerable<string> passkeys)
      {
         ArgumentNullException.ThrowIfNull(cryptographicCenter);
         ArgumentNullException.ThrowIfNull(serializationCenter);
         ArgumentNullException.ThrowIfNull(passwordFactory);
         ArgumentNullException.ThrowIfNull(clipboardManager);
         ArgumentNullException.ThrowIfNull(secretMemoryProtector);
         ArgumentNullException.ThrowIfNull(passkeys);

         // Snapshot once: Create may receive a one-shot sequence, and the
         // constructor plus User.Passkeys both need the same ordered values.
         string[] passkeyList = [.. passkeys];

         if (File.Exists(databaseFile))
         {
            throw new IOException($"'{databaseFile}' database file already exists");
         }

         string databaseFileDirectory = Path.GetDirectoryName(databaseFile) ?? string.Empty;

         if (!Directory.Exists(databaseFileDirectory))
         {
            _ = Directory.CreateDirectory(databaseFileDirectory);
         }

         cryptographicCenter.GenerateRandomKeys(out string publicKey, out string privateKey);

         Database database = new(cryptographicCenter,
            serializationCenter,
            passwordFactory,
            clipboardManager,
            secretMemoryProtector,
            databaseFile,
            FileMode.Create,
            username,
            publicKey,
            passkeyList);

         try
         {
            database.User = new()
            {
               Host = database,
               PrivateKey = secretMemoryProtector.Protect(privateKey),
               ItemId = "U" + cryptographicCenter.GetHash(username),
               Username = username,
               Passkeys = [.. passkeyList.Select(secretMemoryProtector.Protect)],
            };
            database._loggedInUser = database.User;

            database.ActivityCenter.AddActivity(itemId: string.Empty,
               username: username,
               serviceName: null,
               accountName: null,
               fieldName: null,
               fieldValue: null,
               parentName: null,
               eventType: ActivityEventType.DatabaseCreated,
               needsReview: false);

            database._save(logSaveEvent: false);
         }
         catch
         {
            // The first write can fail, on a full disk for instance. Nobody gets the
            // vault then, so nobody can close it: release its file and its lock now,
            // not when the process exits.
            database.Close(logCloseEvent: false, loginTimeoutReached: false);
            throw;
         }

         return database;
      }

      /// <summary>
      /// Opens an existing <c>.pku</c>. <see cref="IDatabase.User"/> stays
      /// <see langword="null"/> until progressive <see cref="Login"/> succeeds
      /// with every passkey, in order. When the opening fails, the file and its lock
      /// are released. Prefer <see cref="OpenAsync"/> from a UI thread.
      /// </summary>
      public static IDatabase Open(ICryptographyCenter cryptographicCenter,
         ISerializationCenter serializationCenter,
         IPasswordFactory passwordFactory,
         IClipboardManager clipboardManager,
         ISecretMemoryProtector secretMemoryProtector,
         string databaseFile,
         string username)
      {
         ArgumentNullException.ThrowIfNull(secretMemoryProtector);

         Database database = new(cryptographicCenter,
            serializationCenter,
            passwordFactory,
            clipboardManager,
            secretMemoryProtector,
            databaseFile,
            FileMode.Open,
            username);

         try
         {
            database.ActivityCenter.AddActivity(itemId: string.Empty,
               username: username,
               serviceName: null,
               accountName: null,
               fieldName: null,
               fieldValue: null,
               parentName: null,
               eventType: ActivityEventType.DatabaseOpened,
               needsReview: false);
         }
         catch (Exception ex) when (ex is ArgumentException or CryptographicException)
         {
            // The key that encrypts the entry comes from the file.
            database.Close(logCloseEvent: false, loginTimeoutReached: false);
            throw new CorruptedSourceException("The public key of the activity log cannot be used.", ex);
         }
         catch
         {
            // Written at once, as nobody is logged in: as in Create, that can fail.
            database.Close(logCloseEvent: false, loginTimeoutReached: false);
            throw;
         }

         return database;
      }

      /// <summary>
      /// Pass-through used by explicit interface getters. Touching any vault
      /// field also resets the inactivity timer, so a read counts as activity.
      /// </summary>
      internal T Get<T>(T value)
      {
         User?.ResetTimer();

         return value;
      }
   }
}
