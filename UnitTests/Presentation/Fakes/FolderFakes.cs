using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>The system killed the app at this instant. No production code catches it.</summary>
   internal sealed class ProcessKilledException : Exception;

   internal enum KillMoment
   {
      Before = 0,

      /// <summary>In the middle of a creation, which leaves half of the content. The other calls are done or not.</summary>
      Halfway = 1,

      After = 2,
   }

   /// <summary>
   /// The folders a user granted, in memory, with Android's manners: names that differ only
   /// by their case are the same name, and a name that is taken gives another one instead of
   /// replacing the file, for a creation and for a rename alike.
   /// </summary>
   internal sealed class InMemoryVaultFolders : IVaultFolders
   {
      public const string Folder = "content://vaults/tree";
      public const string FolderName = "Passkey";

      private readonly Dictionary<string, Dictionary<string, byte[]>> _folders = new(StringComparer.Ordinal)
      {
         [Folder] = _newFolder(),
      };

      private readonly HashSet<string> _withdrawn = new(StringComparer.Ordinal);
      private readonly List<Dictionary<string, byte[]>> _unsynced = [];
      private int _running;
      private bool _isKilled;

      /// <summary>Every call, with the names it was given.</summary>
      public List<string> Calls { get; } = [];

      /// <summary>What the folders are called: "Other" when they are not here.</summary>
      public Dictionary<string, string> DisplayNames { get; } = new(StringComparer.Ordinal) { [Folder] = FolderName };

      /// <summary>What <see cref="KeepOnly"/> last kept.</summary>
      public IReadOnlySet<string>? Kept { get; private set; }

      /// <summary>
      /// Kills the app at this call, counted from 1: that call and all those after it throw,
      /// as nothing of a killed app runs any more.
      /// </summary>
      public (int Call, KillMoment Moment)? KillAt { get; set; }

      /// <summary>This call is refused, counted from 1.</summary>
      public int? RefuseAt { get; set; }

      /// <summary>Runs before each call, with its number: the moment for another device to change a file.</summary>
      public Action<int>? BeforeCall { get; set; }

      /// <summary>A creation fails once this many bytes are written.</summary>
      public int? CutCreateAt { get; set; }

      /// <summary>A creation writes one wrong byte, and says nothing.</summary>
      public bool CorruptCreate { get; set; }

      /// <summary>The access was withdrawn.</summary>
      public bool Revoked { get; set; }

      /// <summary>The storage or its app does not answer.</summary>
      public bool Offline { get; set; }

      /// <summary>No creation, rename nor deletion.</summary>
      public bool ReadOnly { get; set; }

      public bool RefuseDelete { get; set; }

      /// <summary>A rename takes the place of the file that has the name, which the port forbids.</summary>
      public bool RenameReplaces { get; set; }

      /// <summary>What the folder makes of a name it is given.</summary>
      public Func<string, string>? AlterName { get; set; }

      /// <summary>Calls wait for it: a folder slow to answer.</summary>
      public ManualResetEventSlim? Gate { get; set; }

      /// <summary>The thread that must never wait for a folder.</summary>
      public Thread? UiThread { get; set; }

      /// <summary>Names in <paramref name="folder"/>, sorted.</summary>
      public string[] NamesIn(string folder = Folder) => [.. _folders[folder].Keys.Order(StringComparer.Ordinal)];

      /// <summary>What a file holds, or <c>null</c> when it is not there.</summary>
      public byte[]? Peek(string name, string folder = Folder) => _folders[folder].GetValueOrDefault(name);

      /// <summary>Another program writes a file, a new one or not.</summary>
      public void Put(string name, byte[] content, string folder = Folder)
      {
         _ = _folders.TryAdd(folder, _newFolder());
         _folders[folder][name] = content;
      }

      /// <summary>Another program deletes a file.</summary>
      public void Remove(string name, string folder = Folder) => _ = _folders[folder].Remove(name);

      /// <summary>Another device acts right before the first call that starts like this.</summary>
      public void Once(string call, Action action)
         => BeforeCall = number =>
         {
            if (Calls[number - 1].StartsWith(call, StringComparison.Ordinal))
            {
               BeforeCall = null;
               action();
            }
         };

      /// <summary>The first call that starts like this is refused.</summary>
      public void RefuseOnce(string call) => Once(call, () => RefuseAt = Calls.Count);

      /// <summary>The user picks a folder, for the first time or again: a new one is empty.</summary>
      public void Grant(string folder)
      {
         _ = _withdrawn.Remove(folder);
         _ = _folders.TryAdd(folder, _newFolder());
      }

      /// <summary>The user takes back the access to this folder only.</summary>
      public void Withdraw(string folder) => _ = _withdrawn.Add(folder);

      /// <summary>
      /// What a power cut can leave in <see cref="Folder"/>: every state since the last sync,
      /// the present one last.
      /// </summary>
      public IReadOnlyList<Dictionary<string, byte[]>> StatesAfterAPowerCut
         => [.. _unsynced, new(_folders[Folder], StringComparer.OrdinalIgnoreCase)];

      /// <summary>The app starts again on the same folder. Its calls are counted from 1 again.</summary>
      public void Restart()
      {
         _isKilled = false;
         KillAt = null;
         RefuseAt = null;
         Calls.Clear();
      }

      /// <summary>The same folder in another process, with this content.</summary>
      public static InMemoryVaultFolders From(IReadOnlyDictionary<string, byte[]> files)
      {
         InMemoryVaultFolders folders = new();
         foreach ((string name, byte[] content) in files)
         {
            folders.Put(name, content);
         }

         return folders;
      }

      public string GetDisplayName(string folder)
         => _call("GetDisplayName", () =>
         {
            _ = _find(folder);
            return DisplayNames.GetValueOrDefault(folder, "Other");
         });

      public IReadOnlyList<string> List(string folder)
         => _call<IReadOnlyList<string>>("List", () => [.. _find(folder).Keys]);

      public byte[]? Read(string folder, string name, int maxBytes)
         => _call<byte[]?>($"Read {name}", () =>
         {
            byte[] content = _content(folder, name);
            return content.Length > maxBytes ? null : [.. content];
         });

      public string Create(string folder, string name, byte[] content)
         => _call(
            $"Create {name}",
            () =>
            {
               byte[] written = [.. content];
               if (CorruptCreate)
               {
                  written[written.Length / 2] ^= 0xFF;
               }

               if (CutCreateAt is { } length)
               {
                  _ = _add(folder, name, written[..Math.Min(length, written.Length)]);
                  throw new VaultFolderException(VaultFolderIssue.Failed);
               }

               return _add(folder, name, written);
            },
            () => _add(folder, name, content[..(content.Length / 2)]),
            writes: true);

      public string Rename(string folder, string name, string newName)
         => _call(
            $"Rename {name} > {newName}",
            () =>
            {
               byte[] content = _content(folder, name);
               _remember(folder);
               _ = _find(folder).Remove(name);
               string given = RenameReplaces ? newName : _freeName(folder, newName);
               _find(folder)[given] = content;
               return given;
            },
            writes: true);

      public void Sync(string folder, string name)
         => _call($"Sync {name}", () =>
         {
            _ = _content(folder, name);
            _unsynced.Clear();
            return true;
         });

      public void Delete(string folder, string name)
         => _call(
            $"Delete {name}",
            () =>
            {
               _ = _content(folder, name);
               if (RefuseDelete)
               {
                  throw new VaultFolderException(VaultFolderIssue.Failed);
               }

               _remember(folder);
               return _find(folder).Remove(name);
            },
            writes: true);

      public void KeepOnly(IReadOnlySet<string> folders)
         => _call("KeepOnly", () => Kept = folders);

      private static Dictionary<string, byte[]> _newFolder() => new(StringComparer.OrdinalIgnoreCase);

      private Dictionary<string, byte[]> _find(string folder)
         => _folders.TryGetValue(folder, out Dictionary<string, byte[]>? files) && !_withdrawn.Contains(folder)
            ? files
            : throw new VaultFolderException(VaultFolderIssue.AccessLost);

      private byte[] _content(string folder, string name)
         => _find(folder).GetValueOrDefault(name) ?? throw new VaultFolderException(VaultFolderIssue.NotFound);

      private string _add(string folder, string name, byte[] content)
      {
         _remember(folder);
         string given = _freeName(folder, name);
         _find(folder)[given] = content;
         return given;
      }

      private string _freeName(string folder, string name)
      {
         string asked = AlterName?.Invoke(name) ?? name;
         string given = asked;
         for (int i = 1; _find(folder).ContainsKey(given); i++)
         {
            given = $"{Path.GetFileNameWithoutExtension(asked)} ({i}){Path.GetExtension(asked)}";
         }

         return given;
      }

      private void _remember(string folder)
      {
         if (folder == Folder)
         {
            _unsynced.Add(new(_find(folder), StringComparer.OrdinalIgnoreCase));
         }
      }

      private T _call<T>(string call, Func<T> run, Func<T>? half = null, bool writes = false)
      {
         bool isAlone = Interlocked.Increment(ref _running) == 1;
         try
         {
            if (!isAlone)
            {
               throw new InvalidOperationException("Two calls to the folder at once.");
            }

            if (UiThread is { } ui && ReferenceEquals(ui, Thread.CurrentThread))
            {
               throw new InvalidOperationException("The UI thread waits for the folder.");
            }

            if (_isKilled)
            {
               throw new ProcessKilledException();
            }

            Calls.Add(call);
            int number = Calls.Count;
            _killIf(number, KillMoment.Before);
            BeforeCall?.Invoke(number);
            Gate?.Wait();

            if (Revoked)
            {
               throw new VaultFolderException(VaultFolderIssue.AccessLost);
            }

            if (Offline || RefuseAt == number || (ReadOnly && writes))
            {
               throw new VaultFolderException(VaultFolderIssue.Failed);
            }

            if (KillAt == (number, KillMoment.Halfway) && half is not null)
            {
               _ = half();
               _isKilled = true;
               throw new ProcessKilledException();
            }

            T result = run();
            _killIf(number, KillMoment.After);
            return result;
         }
         finally
         {
            _ = Interlocked.Decrement(ref _running);
         }
      }

      private void _killIf(int number, KillMoment moment)
      {
         if (KillAt == (number, moment))
         {
            _isKilled = true;
            throw new ProcessKilledException();
         }
      }
   }

   /// <summary>
   /// A file with the shape of a vault, and no cryptography: enough for whatever moves vaults
   /// around without opening them.
   /// </summary>
   internal static class TestVault
   {
      private const string LOG = "activity";
      private static readonly JsonSerializerOptions _indented = new() { WriteIndented = true };

      /// <param name="edits">What the user typed: two versions with the same one hold the same data.</param>
      /// <param name="auditRows">
      /// Lines that this version adds to the activity log. Each opening adds some, each save
      /// too: of two versions with the same edits, the one with more lines was made from the other.
      /// </param>
      /// <param name="autosave">Changes not saved yet.</param>
      /// <param name="from">The version it was made from, whose log goes on.</param>
      public static byte[] Build(string edits, int auditRows = 1, string? autosave = null, byte[]? from = null)
      {
         IEnumerable<string> added = Enumerable.Range(1, auditRows).Reverse().Select(row => _line($"{edits}, {autosave}, {row}"));
         (string, string) log = (LOG, _log([.. added.Union(from is null ? [] : _linesOf(from))]));
         return autosave is null
            ? Archive(("header", "header"), ("database", edits), log)
            : Archive(("header", "header"), ("database", edits), ("autosave", autosave), log);
      }

      /// <summary>The same file with one wrong byte, in the middle: its list of entries is still right.</summary>
      public static byte[] Damage(byte[] vault)
      {
         byte[] damaged = [.. vault];
         damaged[damaged.Length / 2] ^= 0xFF;
         return damaged;
      }

      /// <summary>An archive with these entries, a vault or not.</summary>
      public static byte[] Archive(params (string Name, string Content)[] entries)
      {
         using MemoryStream file = new();
         using (ZipArchive archive = new(file, ZipArchiveMode.Create, leaveOpen: true))
         {
            foreach ((string name, string content) in entries)
            {
               ZipArchiveEntry entry = archive.CreateEntry(name);
               entry.LastWriteTime = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
               using StreamWriter writer = new(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
               writer.Write(content);
            }
         }

         return file.ToArray();
      }

      /// <summary>What the user typed in this version, or <c>null</c> when the file is not a complete vault.</summary>
      public static string? EditsOf(byte[]? vault)
      {
         if (vault is null || VaultFingerprint.TryRead(vault) is null)
         {
            return null;
         }

         return _read(vault, "autosave") is { } autosave
            ? $"{_read(vault, "database")}+{autosave}"
            : _read(vault, "database");
      }

      // As Core writes a line: encrypted with a key of its own, so never twice the same.
      private static string _line(string seed)
         => JsonSerializer.Serialize(new
         {
            Key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed))),
            Value = Convert.ToBase64String(SHA512.HashData(Encoding.UTF8.GetBytes(seed))),
         });

      // As Core writes the log: newest line first, in JSON, then GZip, then Base64.
      private static string _log(string[] lines)
      {
         using MemoryStream compressed = new();
         using (GZipStream gzip = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
         {
            JsonSerializer.Serialize(gzip, new { ActivityList = lines, PublicKey = "key", Signature = "signature", SealedCount = lines.Length }, _indented);
         }

         return Convert.ToBase64String(compressed.ToArray());
      }

      private static string[] _linesOf(byte[] vault)
      {
         using GZipStream json = new(new MemoryStream(Convert.FromBase64String(_read(vault, LOG)!)), CompressionMode.Decompress);
         using JsonDocument log = JsonDocument.Parse(json);
         return [.. log.RootElement.GetProperty("ActivityList").EnumerateArray().Select(static line => line.GetString()!)];
      }

      private static string? _read(byte[] vault, string name)
      {
         using ZipArchive archive = new(new MemoryStream(vault), ZipArchiveMode.Read);
         if (archive.GetEntry(name) is not { } entry)
         {
            return null;
         }

         using StreamReader reader = new(entry.Open(), Encoding.UTF8);
         return reader.ReadToEnd();
      }
   }
}
