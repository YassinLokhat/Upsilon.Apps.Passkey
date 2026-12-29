using FluentAssertions;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;
using Upsilon.Apps.Passkey.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform
{
   public static class UnitTestsHelper
   {
      public static readonly int RANDOMIZED_TESTS_LOOP = 10;

      public static readonly ICryptographyCenter CryptographyCenter = new CryptographyCenter();
      public static readonly ISerializationCenter SerializationCenter = new JsonSerializationCenter();
      public static readonly IPasswordFactory PasswordFactory = new PasswordFactory();
      /// <summary>No network — use for vault create/open so alert scans stay fast.</summary>
      public static readonly IPasswordFactory FastPasswordFactory = new FakePasswordFactory();
      public static readonly IClipboardManager ClipboardManager = new FakeClipboardManager();
      public static readonly ISecretMemoryProtector SecretMemoryProtector = new SecretMemoryProtector();

      public static string ComputeTestDirectory([CallerMemberName] string username = "") => $"./TestFiles/{username}";
      public static string ComputeDatabaseFileDirectory([CallerMemberName] string username = "") => $"{ComputeTestDirectory(username)}/{CryptographyCenter.GetHash(username)}";
      public static string ComputeDatabaseFilePath([CallerMemberName] string username = "") => $"{ComputeDatabaseFileDirectory(username)}/{CryptographyCenter.GetHash(username)}.pku";

      public static string ReadFileZipEntry(string zipFile, string fileEntry)
      {
         using ZipArchive archive = ZipFile.OpenRead(zipFile);
         ZipArchiveEntry zipEntry = archive.GetEntry(fileEntry)
            ?? throw new FileNotFoundException($"The file entry '{fileEntry}' not found in the archive {zipFile}.", $"{zipFile}/{fileEntry}");

         using Stream stream = zipEntry.Open();
         using StreamReader reader = new(stream, Encoding.UTF8);

         return reader.ReadToEnd();
      }

      public static void WriteFileZipEntry(string zipFile, string fileEntry, string content)
      {
         using ZipArchive archive = ZipFile.Open(zipFile, ZipArchiveMode.Update, Encoding.UTF8);

         archive.GetEntry(fileEntry)?.Delete();

         ZipArchiveEntry entry = archive.CreateEntry(fileEntry);

         using Stream stream = entry.Open();
         using StreamWriter writer = new(stream, Encoding.UTF8);

         writer.Write(content);
      }

      // Reproduces the FileLocker pipeline for the (unencrypted) activity entry:
      // the stored content is base64(gzip(json)). This lets a test surgically
      // tamper with the activity log to exercise the integrity checks.
      public static void TamperActivityLogSignature(string databaseFile)
      {
         JsonNode node = _readActivityNode(databaseFile);
         node["Signature"] = "";

         _writeActivityNode(databaseFile, node);
      }

      // Drops one entry from the sealed log while leaving SealedCount untouched,
      // so the stored list becomes shorter than the count it claims to have
      // sealed: a rollback/truncation of the log.
      public static void TamperActivityLogTruncate(string databaseFile)
      {
         JsonNode node = _readActivityNode(databaseFile);
         JsonArray list = node["ActivityList"]!.AsArray();

         list.RemoveAt(list.Count - 1);

         _writeActivityNode(databaseFile, node);
      }

      // Swaps in an attacker-controlled key pair's public key. The private key
      // that anchors verification still lives in the tamper-proof database, so
      // the stored public key no longer matches it: a key substitution.
      public static void TamperActivityLogPublicKey(string databaseFile)
         => TamperActivityLogPublicKey(databaseFile, out _);

      // Same key substitution, handing back the attacker's private key so a test
      // can check which stored entries the attacker is able to read.
      public static void TamperActivityLogPublicKey(string databaseFile, out string attackerPrivateKey)
      {
         CryptographyCenter.GenerateRandomKeys(out string attackerPublicKey, out attackerPrivateKey);

         JsonNode node = _readActivityNode(databaseFile);
         node["PublicKey"] = attackerPublicKey;

         _writeActivityNode(databaseFile, node);
      }

      // Reorders two sealed entries, which changes the canonical content the seal
      // was computed over without adding or removing anything: a reordering.
      public static void TamperActivityLogReorder(string databaseFile)
      {
         JsonNode node = _readActivityNode(databaseFile);
         JsonArray list = node["ActivityList"]!.AsArray();

         string first = list[0]!.GetValue<string>();
         string second = list[1]!.GetValue<string>();
         list[0] = second;
         list[1] = first;

         _writeActivityNode(databaseFile, node);
      }

      // Prepends an entry to the log, count times, as anyone holding the file
      // can. Entries are stored newest-first and the seal covers only the oldest
      // SealedCount ones, so the entries join the unsealed part and the seal
      // still verifies.
      public static void InjectActivityLogEntry(string databaseFile, string entry, int count = 1)
      {
         JsonNode node = _readActivityNode(databaseFile);
         IEnumerable<string> storedEntries = node["ActivityList"]!.AsArray().Select(x => x!.GetValue<string>());
         node["ActivityList"] = new JsonArray([.. Enumerable.Repeat(entry, count).Concat(storedEntries).Select(x => (JsonNode?)x)]);

         _writeActivityNode(databaseFile, node);
      }

      // Prepends one entry, its characters as they are: JSON reads a bare '+' as
      // well as the \u002B a session writes.
      public static void InjectUnescapedActivityLogEntry(string databaseFile, string entry)
      {
         JsonNode node = _readActivityNode(databaseFile);
         node["ActivityList"]!.AsArray().Insert(0, entry);

         WriteFileZipEntry(databaseFile, "activity", _compress(node.ToJsonString(_unescapedJson)));
      }

      private static readonly JsonSerializerOptions _unescapedJson = new()
      {
         Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
      };

      public static string ReadActivityLogPublicKey(string databaseFile)
         => _readActivityNode(databaseFile)["PublicKey"]!.GetValue<string>();

      public static int ReadActivityLogSealedCount(string databaseFile)
         => _readActivityNode(databaseFile)["SealedCount"]!.GetValue<int>();

      public static string[] ReadActivityLogEntries(string databaseFile)
         => [.. _readActivityNode(databaseFile)["ActivityList"]!.AsArray().Select(x => x!.GetValue<string>())];

      // Decrypts one stored entry with the given private key, or returns null
      // when that key cannot read it.
      public static string? TryDecryptActivityLogEntry(string entry, string privateKey)
      {
         try
         {
            return CryptographyCenter.DecryptAsymmetrically(entry, privateKey);
         }
         catch (Exception ex) when (ex is WrongPasswordException or CorruptedSourceException)
         {
            return null;
         }
      }

      // Reproduces the FileLocker pipeline for the (unencrypted) header entry:
      // the stored content is base64(gzip(json)). Lowers the work factor so
      // Open's KDF floor can be exercised without minting a whole weak vault.
      public static void TamperKdfHeaderIterations(string databaseFile, int iterations)
      {
         JsonNode node = JsonNode.Parse(_decompress(ReadFileZipEntry(databaseFile, "header")))!;
         node["Iterations"] = iterations;
         WriteFileZipEntry(databaseFile, "header", _compress(node.ToJsonString()));
      }

      // Adds to the header random text that no session writes, and that reading it
      // ignores: the header is neither encrypted nor sealed.
      public static void PadHeader(string databaseFile, int byteCount)
      {
         JsonNode node = JsonNode.Parse(_decompress(ReadFileZipEntry(databaseFile, "header")))!;
         node["Padding"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(byteCount));
         WriteFileZipEntry(databaseFile, "header", _compress(node.ToJsonString()));
      }

      // Replaces the content of an entry that is not encrypted: the header or the
      // activity log.
      public static void WriteEntryText(string databaseFile, string fileEntry, string text)
         => WriteFileZipEntry(databaseFile, fileEntry, _compress(text));

      // Replaces the encrypted database entry with opaque garbage so Login with
      // the correct passkeys fails the outer AEAD layer as CorruptedSourceException
      // rather than WrongPasswordException.
      public static void TamperDatabaseEntryCorrupt(string databaseFile)
      {
         WriteFileZipEntry(databaseFile, "database", Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
      }

      private static JsonNode _readActivityNode(string databaseFile)
         => JsonNode.Parse(_decompress(ReadFileZipEntry(databaseFile, "activity")))!;

      private static void _writeActivityNode(string databaseFile, JsonNode node)
         => WriteFileZipEntry(databaseFile, "activity", _compress(node.ToJsonString()));

      private static string _compress(string text)
      {
         byte[] bytes = Encoding.UTF8.GetBytes(text);
         using MemoryStream msi = new(bytes);
         using MemoryStream mso = new();
         using (GZipStream gs = new(mso, CompressionLevel.SmallestSize))
         {
            msi.CopyTo(gs);
         }
         return Convert.ToBase64String(mso.ToArray());
      }

      private static string _decompress(string compressedText)
      {
         byte[] bytes = Convert.FromBase64String(compressedText);
         using MemoryStream msi = new(bytes);
         using MemoryStream mso = new();
         using (GZipStream gs = new(msi, CompressionMode.Decompress))
         {
            gs.CopyTo(mso);
         }
         return Encoding.UTF8.GetString(mso.ToArray());
      }

      public static string GetTestFilePath(string fileName, bool createIfNotExists = false)
      {
         string filePath = $"./TestFiles/{fileName}";

         if (!File.Exists(filePath)
            && createIfNotExists)
         {
            string fileDirectory = Path.GetDirectoryName(filePath);
            if (!Directory.Exists(fileDirectory))
            {
               Directory.CreateDirectory(fileDirectory);
            }

            File.Create(filePath).Close();
         }

         return filePath;
      }

      public static IDatabase CreateTestDatabase(string[] passkeys = null, [CallerMemberName] string username = "")
      {
         string databaseFile = ComputeDatabaseFilePath(username);

         passkeys ??= GetRandomStringArray();

         IDatabase database = Database.Create(CryptographyCenter,
            SerializationCenter,
            FastPasswordFactory,
            ClipboardManager,
            SecretMemoryProtector,
            databaseFile,
            username,
            passkeys);

         return database;
      }

      public static IDatabase OpenTestDatabase(string[] passkeys, out IAlert[] detectedAlerts, AutoSaveMergeBehavior mergeAutoSave = AutoSaveMergeBehavior.DontMergeAndRemoveAutoSaveFile, [CallerMemberName] string username = "")
      {
         string databaseFile = ComputeDatabaseFilePath(username);

         TaskCompletionSource<IAlert[]> scanDone = new();

         IDatabase database = Database.Open(CryptographyCenter,
            SerializationCenter,
            FastPasswordFactory,
            ClipboardManager,
            SecretMemoryProtector,
            databaseFile,
            username);

         database.AutoSaveDetected += (s, e) => { e.MergeBehavior = mergeAutoSave; };
         void OnScanCompleted(object? sender, EventArgs e)
            => _ = scanDone.TrySetResult(FlattenCoreAlerts(database));
         database.CoreAlertsScanCompleted += OnScanCompleted;

         foreach (string passkey in passkeys)
         {
            _ = database.Login(passkey);
         }

         if (database.User is null)
         {
            database.CoreAlertsScanCompleted -= OnScanCompleted;
            detectedAlerts = [];
            return database;
         }

         if (!scanDone.Task.Wait(TimeSpan.FromSeconds(30)))
         {
            database.CoreAlertsScanCompleted -= OnScanCompleted;
            throw new TimeoutException("Timed out waiting for CoreAlertsScanCompleted after login.");
         }

         database.CoreAlertsScanCompleted -= OnScanCompleted;
         detectedAlerts = scanDone.Task.Result;

         return database;
      }

      /// <summary>The whole vault, open or not.</summary>
      public static byte[] ReadVault([CallerMemberName] string username = "")
      {
         using FileStream stream = new(ComputeDatabaseFilePath(username), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
         byte[] vault = new byte[stream.Length];
         stream.ReadExactly(vault);
         return vault;
      }

      public static IAlert[] FlattenCoreAlerts(IDatabase database)
         => [.. database.CoreAlerts.Values.SelectMany(static list => list)];

      public static void ClearTestEnvironment([CallerMemberName] string username = "")
      {
         string directory = ComputeTestDirectory(username);

         if (Directory.Exists(directory))
         {
            Directory.Delete(directory, true);
         }
      }

      /// <summary>
      /// Keeps a file from being deleted until the returned object is disposed.
      /// On Windows, another handle that does not share deletion is enough. No
      /// handle prevents it elsewhere, but a read-only directory does, except for
      /// root: the test is then skipped.
      /// </summary>
      public static IDisposable RefuseDeletion(string filePath)
      {
         if (OperatingSystem.IsWindows())
         {
            return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
         }

         if (Environment.IsPrivilegedProcess)
         {
            Assert.Inconclusive("Root deletes files in a read-only directory too.");
         }

         return new ReadOnlyDirectory(Path.GetDirectoryName(filePath)!);
      }

      [UnsupportedOSPlatform("windows")]
      private sealed class ReadOnlyDirectory : IDisposable
      {
         private readonly string _path;
         private readonly UnixFileMode _mode;

         public ReadOnlyDirectory(string path)
         {
            _path = path;
            _mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
         }

         public void Dispose() => File.SetUnixFileMode(_path, _mode);
      }

      public static string GetUsername([CallerMemberName] string username = "") => username;

      private static RandomNumberGenerator _random => RandomNumberGenerator.Create();

      public static string[] GetRandomStringArray(int count = 0)
      {
         if (count == 0)
         {
            count = GetRandomInt(2, 5);
         }

         List<string> passkeys = [];
         for (int i = 0; i < count; i++)
         {
            passkeys.Add(GetRandomString());
         }

         return [.. passkeys];
      }

      public static Identifier Id(string value)
         => new(IdentifierTypeDetector.Detect(value), value);

      public static Identifier[] Ids(params string[] values)
         => [.. values.Select(Id)];

      public static Identifier[] Ids(IEnumerable<string> values)
         => [.. values.Select(Id)];

      public static IdentifierType GetRandomIdentifierType()
      {
         IdentifierType[] types = Enum.GetValues<IdentifierType>();
         return types[GetRandomInt(0, types.Length)];
      }

      /// <summary>
      /// Builds an identifier with a random <see cref="IdentifierType"/> and a
      /// value shaped for that type (so CSV re-detection stays coherent for
      /// Email / PhoneNumber).
      /// </summary>
      public static Identifier GetRandomIdentifier()
      {
         IdentifierType type = GetRandomIdentifierType();
         string token = GetRandomString(min: 8, max: 12);

         string value = type switch
         {
            IdentifierType.Email => $"??{token}@test.te",
            IdentifierType.PhoneNumber => $"+33 6 {GetRandomInt(10, 99)} {GetRandomInt(10, 99)} {GetRandomInt(10, 99)} {GetRandomInt(10, 99)}",
            _ => token,
         };

         return new Identifier(type, value);
      }

      public static Identifier[] GetRandomIdentifierArray(int count = 0)
      {
         if (count == 0)
         {
            count = GetRandomInt(2, 5);
         }

         return [.. Enumerable.Range(0, count).Select(_ => GetRandomIdentifier())];
      }

      public static string GetRandomString(int min = 16, int max = 0)
      {
         if (max == 0)
         {
            max = min + 10;
         }

         int length = GetRandomInt(min, max);

         // Ensure SecretQuality passes (length + mixed classes) so vault tests
         // are not flooded by WeakPasskey / WeakAccountPassword noise.
         const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
         char[] chars = new char[length];
         chars[0] = 'A';
         chars[1] = 'a';
         chars[2] = '2';
         chars[3] = '!';
         for (int i = 4; i < length; i++)
         {
            chars[i] = alphabet[GetRandomInt(0, alphabet.Length - 1)];
         }

         return new string(chars);
      }

      public static int GetRandomInt(int max) => GetRandomInt(0, max);

      public static int GetRandomInt(int min, int max)
      {
         byte[] randomBytes = new byte[4];
         _random.GetBytes(randomBytes);

         uint value = BitConverter.ToUInt32(randomBytes, 0);

         uint interval = (uint)(max - min);
         value = value % interval;
         value += (uint)min;

         return (int)value;
      }

      // Alert scans publish twice (local phase, then leak phase). Completing on
      // the first CoreAlertsScanCompleted can observe stale PasswordLeaked rows
      // or a VaultSecuritySettings snapshot from an earlier in-flight generation
      // (especially under Linux CI scheduling). Wait until completions go quiet.
      private static readonly TimeSpan _alertScanSettle = TimeSpan.FromMilliseconds(250);
      private static readonly TimeSpan _alertScanSinglePublishGrace = TimeSpan.FromMilliseconds(750);

      /// <summary>
      /// Subscribes to <see cref="IDatabase.CoreAlertsScanCompleted"/>, then runs
      /// <paramref name="trigger"/> (typically <see cref="IDatabase.Save"/>) and
      /// waits until the post-trigger scan wave settles with a non-empty alert of
      /// <paramref name="kind"/>. Completing only after quiescence (not on the
      /// first phase-1 pulse) avoids racing ahead of the leak phase and of paired
      /// handlers such as <c>AlertBroker.NotifiedAlertsChanged</c>.
      /// </summary>
      public static IAlert[] WaitForAlertKind(IDatabase database, string kind, Action trigger, TimeSpan? timeout = null)
      {
         timeout ??= TimeSpan.FromSeconds(15);
         DateTime deadline = DateTime.UtcNow + timeout.Value;

         using ManualResetEventSlim pulse = new(false);
         void OnCompleted(object? sender, EventArgs e) => pulse.Set();

         database.CoreAlertsScanCompleted += OnCompleted;

         try
         {
            // Do not complete from a pre-trigger CoreAlerts snapshot: Create/login
            // may already have published a stale VaultSecuritySettings (default
            // timeouts are 0) before the test mutates settings/accounts.
            trigger();

            while (DateTime.UtcNow < deadline)
            {
               _waitForAlertScanQuiescence(pulse, deadline);

               if (database.CoreAlerts.TryGetValue(kind, out IReadOnlyList<IAlert>? current)
                  && current.Count > 0)
               {
                  return [.. current];
               }
            }

            throw new TimeoutException($"Timed out waiting for alert kind '{kind}'.");
         }
         finally
         {
            database.CoreAlertsScanCompleted -= OnCompleted;
         }
      }

      /// <summary>
      /// Subscribes to <see cref="IDatabase.CoreAlertsScanCompleted"/> then runs
      /// <paramref name="trigger"/> and waits until the post-trigger scan wave
      /// (local + leak phases) settles, returning a flattened
      /// <see cref="IDatabase.CoreAlerts"/> snapshot.
      /// </summary>
      public static IAlert[] WaitForAlerts(IDatabase database, Action trigger, TimeSpan? timeout = null)
      {
         timeout ??= TimeSpan.FromSeconds(15);
         DateTime deadline = DateTime.UtcNow + timeout.Value;

         using ManualResetEventSlim pulse = new(false);
         void OnCompleted(object? sender, EventArgs e) => pulse.Set();

         database.CoreAlertsScanCompleted += OnCompleted;

         try
         {
            trigger();
            _waitForAlertScanQuiescence(pulse, deadline);
            return FlattenCoreAlerts(database);
         }
         finally
         {
            database.CoreAlertsScanCompleted -= OnCompleted;
         }
      }

      private static void _waitForAlertScanQuiescence(ManualResetEventSlim pulse, DateTime deadline)
      {
         int pulses = 0;
         DateTime? singlePublishQuietSince = null;

         while (DateTime.UtcNow < deadline)
         {
            int remainingMs = (int)Math.Ceiling((deadline - DateTime.UtcNow).TotalMilliseconds);
            if (remainingMs <= 0)
            {
               break;
            }

            int waitMs = Math.Min(remainingMs, (int)_alertScanSettle.TotalMilliseconds);
            if (pulse.Wait(waitMs))
            {
               do
               {
                  pulses++;
                  singlePublishQuietSince = null;
                  pulse.Reset();
               }
               while (pulse.Wait(0));

               continue;
            }

            if (pulses == 0)
            {
               continue;
            }

            // Two publishes (phase 1 + leak) is the common path — settle after both.
            if (pulses >= 2)
            {
               return;
            }

            // Some scans only raise ScanCompleted once (e.g. superseded leak phase).
            singlePublishQuietSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - singlePublishQuietSince.Value >= _alertScanSinglePublishGrace)
            {
               return;
            }
         }

         if (pulses == 0)
         {
            throw new TimeoutException("Timed out waiting for a Core alert scan.");
         }
      }

      public static void LastActivitiesShouldMatch(IDatabase database, ExpectedActivity[] expectedActivities)
      {
         ExpectedActivity[] actual = database.Activities
            .Select(_toExpected)
            .ToArray();

         _lastActivitiesShouldMatch(actual, expectedActivities);
      }

      public static void LastActivityAlertsShouldMatch(IDatabase database, ExpectedActivity[] expectedActivities)
      {
         IActivityReviewAlert? activityAlert = null;
         if (database.CoreAlerts.TryGetValue(AlertKinds.ActivityReview, out IReadOnlyList<IAlert>? existing)
            && existing.OfType<IActivityReviewAlert>().FirstOrDefault() is { } current)
         {
            activityAlert = current;
         }
         else
         {
            IAlert[] alerts = WaitForAlertKind(database, AlertKinds.ActivityReview, database.RefreshAlerts);
            activityAlert = alerts.OfType<IActivityReviewAlert>().FirstOrDefault();
         }

         _ = activityAlert.Should().NotBeNull("ActivityReview alerts should be available");

         ExpectedActivity[] actual = activityAlert!.Activities
            .Select(_toExpected)
            .ToArray();

         _lastActivitiesShouldMatch(actual, expectedActivities);
      }

      private static ExpectedActivity _toExpected(IActivity activity)
         => new(activity.EventType,
            activity.NeedsReview,
            Username: _normalize(activity.Username),
            ServiceName: _normalize(activity.ServiceName),
            AccountName: _normalize(activity.AccountName),
            FieldName: _normalize(activity.FieldName),
            FieldValue: _normalize(activity.FieldValue),
            ParentName: _normalize(activity.ParentName));

      private static string? _normalize(string? value)
         => string.IsNullOrEmpty(value) ? null : value;

      private static void _lastActivitiesShouldMatch(ExpectedActivity[] actualActivities, ExpectedActivity[] expectedActivities)
      {
         ExpectedActivity[] normalizedExpected = [.. expectedActivities.Select(e => e with
         {
            Username = _normalize(e.Username),
            ServiceName = _normalize(e.ServiceName),
            AccountName = _normalize(e.AccountName),
            FieldName = _normalize(e.FieldName),
            FieldValue = _normalize(e.FieldValue),
            ParentName = _normalize(e.ParentName),
         })];

         for (int i = normalizedExpected.Length - 1; i >= 0; i--)
         {
            _ = actualActivities[i].Should().Be(normalizedExpected[i],
               because: $"activity at index {i} (0 = newest)");
         }
      }
   }
}
