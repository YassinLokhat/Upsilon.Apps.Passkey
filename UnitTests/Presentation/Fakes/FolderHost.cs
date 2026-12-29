using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>
   /// What a stopped app leaves on the device: the files of the user's folder, and its own
   /// private files, by relative path.
   /// </summary>
   /// <param name="Expected">
   /// What the user typed, on this device or another one, and nobody has replaced knowingly:
   /// the folder holds all of it once the app has started again.
   /// </param>
   internal sealed record DeviceState(
      IReadOnlyDictionary<string, byte[]> Folder,
      IReadOnlyDictionary<string, byte[]> Private,
      IReadOnlySet<string> Expected)
   {
      /// <summary>The same for two states that hold the same files: the private directories have random names.</summary>
      public string Key => string.Join(
         '\n',
         [
            string.Join(' ', Expected.Order(StringComparer.Ordinal)),
            .. _describe(Folder),
            .. Private
               .GroupBy(static file => Path.GetDirectoryName(file.Key))
               .Select(static copy => string.Join(' ', _describe(copy.ToDictionary(static file => Path.GetFileName(file.Key), static file => file.Value))))
               .Order(StringComparer.Ordinal),
         ]);

      /// <summary>What the user typed, in each complete vault of the folder.</summary>
      public IReadOnlyList<string> EditsInFolder => [.. Folder.Values.Select(TestVault.EditsOf).OfType<string>()];

      /// <summary>What the user typed, in each complete private copy.</summary>
      public IReadOnlyList<string> PrivateEdits => [.. Private.Values.Select(TestVault.EditsOf).OfType<string>()];

      private static IEnumerable<string> _describe(IReadOnlyDictionary<string, byte[]> files)
         => files.OrderBy(static file => file.Key, StringComparer.Ordinal).Select(static file => $"{file.Key}={VaultFingerprint.HashOf(file.Value)}");
   }

   /// <summary>
   /// A device: a folder of the user and the app's private directory, which both outlive the
   /// app. The operations go through the queue of <see cref="AppServices.Session"/>, as in the
   /// app: a test that uses it does not run beside another one.
   /// </summary>
   internal sealed class FolderHost : IDisposable
   {
      public const string Vault = "vault.pku";

      private readonly string _privateDirectory = Path.Join(Path.GetTempPath(), $"passkey-private-{Guid.NewGuid():N}");
      private readonly HashSet<string> _expected = new(StringComparer.Ordinal);

      /// <param name="state">What an earlier run of the app left; a new device when <c>null</c>.</param>
      public FolderHost(DeviceState? state = null)
      {
         Folders = state is null ? new InMemoryVaultFolders() : InMemoryVaultFolders.From(state.Folder);
         foreach ((string path, byte[] content) in state?.Private ?? new Dictionary<string, byte[]>())
         {
            string file = Path.Join(_privateDirectory, path);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
         }

         _expected.UnionWith(state?.Expected ?? new HashSet<string>());
         Vaults = new FolderVaults(Folders, _privateDirectory, Time);
      }

      public InMemoryVaultFolders Folders { get; }

      public ManualTimeProvider Time { get; } = new();

      public FolderVaults Vaults { get; private set; }

      /// <summary>What the last opening found.</summary>
      public VaultCheckoutResult? LastCheckout { get; private set; }

      /// <summary>Every private copy on the device.</summary>
      public IReadOnlyList<WorkingCopy> PrivateCopies => WorkingCopy.Enumerate(_privateDirectory);

      public DeviceState State => new(
         Folders.NamesIn().ToDictionary(static name => name, name => Folders.Peek(name)!),
         Directory.Exists(_privateDirectory)
            ? Directory.EnumerateFiles(_privateDirectory, "*", SearchOption.AllDirectories)
               .ToDictionary(file => Path.GetRelativePath(_privateDirectory, file), File.ReadAllBytes)
            : [],
         new HashSet<string>(_expected));

      /// <summary>File name of the vault that the login looks for with this username.</summary>
      public static string NameOf(string username) => $"{UnitTestsHelper.CryptographyCenter.GetHash(username)}.pku";

      /// <summary>The folder has a vault of this user, a real one, that a login can open.</summary>
      /// <param name="fileName">Defaults to <see cref="NameOf"/>.</param>
      /// <returns>Its only passkey.</returns>
      public string PutVaultOf(string username, string? fileName = null)
      {
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(1);
         UnitTestsHelper.ClearTestEnvironment(username);
         UnitTestsHelper.CreateTestDatabase(passkeys, username).Close();
         Folders.Put(fileName ?? NameOf(username), UnitTestsHelper.ReadVault(username));
         UnitTestsHelper.ClearTestEnvironment(username);
         return passkeys[0];
      }

      /// <summary>What the user typed, in this file of the folder.</summary>
      public string? EditsIn(string fileName = Vault) => TestVault.EditsOf(Folders.Peek(fileName));

      /// <summary>The app starts again, killed or not.</summary>
      public void Restart()
      {
         Folders.Restart();
         Vaults = new FolderVaults(Folders, _privateDirectory, Time);
      }

      public Task<IVaultSource> OpenAsync(string fileName = Vault) => _checkOutAsync(Vaults.OpenAsync(_locate(fileName)));

      public Task<IVaultSource> CreateAsync(string fileName = Vault) => _checkOutAsync(Vaults.CreateAsync(_locate(fileName)));

      public Task<bool> ExistsAsync(string fileName = Vault) => Vaults.ExistsAsync(_locate(fileName));

      /// <summary>Another device opens the vault of the folder, changes it and saves it there.</summary>
      public void EditElsewhere(string edits, string fileName = Vault)
      {
         byte[]? opened = Folders.Peek(fileName);
         _replace(TestVault.EditsOf(opened), edits);
         Folders.Put(fileName, TestVault.Build(edits, from: opened));
      }

      /// <summary>
      /// Another device puts its own version there, made from an older one: it has not seen
      /// the one it replaces.
      /// </summary>
      public void OverwriteElsewhere(string edits, byte[]? from = null, string fileName = Vault)
      {
         _ = _expected.Add(edits);
         Folders.Put(fileName, TestVault.Build(edits, from: from));
      }

      /// <summary>Another device deletes the vault, or the user does with another app.</summary>
      public void RemoveElsewhere(string fileName = Vault)
      {
         _replace(EditsIn(fileName), edits: null);
         Folders.Remove(fileName);
      }

      /// <summary>As Core does: the activity log goes on.</summary>
      /// <returns>The vault that Core has open now.</returns>
      public byte[] Save(IVaultSource source, string edits, int auditRows = 1)
      {
         byte[]? opened = File.Exists(source.WorkingPath) ? File.ReadAllBytes(source.WorkingPath) : null;
         byte[] vault = TestVault.Build(edits, auditRows, from: opened);
         _replace(TestVault.EditsOf(opened), edits);
         Save(source, vault);
         return vault;
      }

      /// <summary>As Core does: the vault is replaced in one step.</summary>
      public static void Save(IVaultSource source, byte[] vault)
      {
         string temporary = $"{source.WorkingPath}.{Guid.NewGuid():N}.tmp";
         File.WriteAllBytes(temporary, vault);
         File.Move(temporary, source.WorkingPath, overwrite: true);
      }

      public static Task<VaultWriteBackResult> WriteBackAsync(IVaultSource source)
         => AppServices.Session.RunSourceOperationAsync(() => source.WriteBackAsync());

      /// <summary>What the user typed, in the private copy that Core has open.</summary>
      public static string? EditsOpen(IVaultSource source) => TestVault.EditsOf(File.ReadAllBytes(source.WorkingPath));

      public static Task<bool> RenameAsync(IVaultSource source, string newFileName)
         => AppServices.Session.RunSourceOperationAsync(() => source.RenameAsync(newFileName));

      /// <summary>As the session does: Core deletes its file first.</summary>
      public Task<bool> DeleteAsync(IVaultSource source)
      {
         _replace(EditsOpen(source), edits: null);
         File.Delete(source.WorkingPath);
         return AppServices.Session.RunSourceOperationAsync(() => source.DeleteAsync());
      }

      public static Task DisposeAsync(IVaultSource source)
         => AppServices.Session.RunSourceOperationAsync(async () =>
         {
            await source.DisposeAsync();
            return true;
         });

      /// <summary>The end of a session: a last write, then the private copy goes.</summary>
      public static async Task<VaultWriteBackResult> CloseAsync(IVaultSource source)
      {
         VaultWriteBackResult result = await WriteBackAsync(source);
         await DisposeAsync(source);
         return result;
      }

      /// <summary>A session saves <paramref name="vault"/>, but the folder does not answer.</summary>
      public async Task LeaveUnsentAsync(byte[] vault)
      {
         IVaultSource source = await OpenAsync();
         Save(source, vault);
         Folders.Offline = true;
         try
         {
            _ = await CloseAsync(source);
            Assert.Fail("The folder answered.");
         }
         catch (VaultFolderException)
         {
            await DisposeAsync(source);
         }

         Folders.Offline = false;
      }

      public void Dispose()
      {
         // A session that just ended may still be writing there.
         _ = AppServices.Session.FlushWriteBacksAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
         if (Directory.Exists(_privateDirectory))
         {
            Directory.Delete(_privateDirectory, recursive: true);
         }
      }

      private void _replace(string? former, string? edits)
      {
         _ = former is not null && _expected.Remove(former);
         _ = edits is not null && _expected.Add(edits);
      }

      private string _locate(string fileName) => Vaults.Locate(InMemoryVaultFolders.Folder, fileName);

      private async Task<IVaultSource> _checkOutAsync(Task<IVaultSource> opening)
      {
         IVaultSource source = await opening;
         LastCheckout = await AppServices.Session.RunSourceOperationAsync(() => source.CheckoutAsync());
         return source;
      }
   }
}
