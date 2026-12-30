using FluentAssertions;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class PathVaultSourceTests
   {
      [TestMethod]
      public async Task PathVaultSource_WriteBack_IsSkipped()
      {
         string temp = Path.Join(Path.GetTempPath(), $"pku-{Guid.NewGuid():N}.pku");
         try
         {
            await File.WriteAllTextAsync(temp, "x").ConfigureAwait(false);
            IVaultSource source = new PathVaultSource(temp);
            source.WorkingPath.Should().Be(Path.GetFullPath(temp));
            (await source.WriteBackAsync().ConfigureAwait(false)).Should().Be(VaultWriteBackResult.Skipped);
         }
         finally
         {
            if (File.Exists(temp))
            {
               File.Delete(temp);
            }
         }
      }

      [TestMethod]
      public async Task Delete_RemovesOnlyThisVaultsReplaceLeftovers()
      {
         string dir = Directory.CreateDirectory(Path.Join(Path.GetTempPath(), $"pku-{Guid.NewGuid():N}")).FullName;
         try
         {
            string vault = Path.Join(dir, "a.pku");
            string ownTmp = $"{vault}.{Guid.NewGuid():N}.tmp";
            string[] untouched =
            [
               Path.Join(dir, $"a.pku2.{Guid.NewGuid():N}.tmp"),
               Path.Join(dir, $"b.pku.{Guid.NewGuid():N}.tmp"),
               $"{vault}.notahexguid.tmp",
               Path.Join(dir, "b.pku"),
            ];
            foreach (string file in untouched.Append(ownTmp))
            {
               await File.WriteAllTextAsync(file, "x");
            }

            PathVaultSource source = new(vault);
            _ = (await source.DeleteAsync()).Should().BeTrue();

            _ = File.Exists(ownTmp).Should().BeFalse();
            _ = untouched.Should().OnlyContain(x => File.Exists(x));

            await File.WriteAllTextAsync(vault, "x");
            _ = (await source.DeleteAsync()).Should().BeFalse("Core did not delete the vault");
         }
         finally
         {
            Directory.Delete(dir, recursive: true);
         }
      }

      [TestMethod]
      /*
       * On a host with paths, the address of a vault is its path, and what the factory
       * answers is already known: its callers never wait.
       */
      public async Task Factory_FindsAndCreatesVaultsByPath()
      {
         string dir = Path.Join(Path.GetTempPath(), $"pku-{Guid.NewGuid():N}");
         PathVaultSourceFactory factory = new();
         try
         {
            string location = factory.Locate(dir, "a.pku");
            _ = location.Should().Be(Path.GetFullPath(Path.Join(dir, "a.pku")));
            _ = _now(factory.GetFolderLabelAsync(dir)).Should().Be(dir);
            _ = _now(factory.ExistsAsync(location)).Should().BeFalse();
            await File.WriteAllTextAsync(_now(factory.CreateAsync(location)).WorkingPath, "vault");

            _ = _now(factory.ExistsAsync(location)).Should().BeTrue();
            IVaultSource source = _now(factory.OpenAsync(location));
            _ = _now(source.CheckoutAsync()).Should().Be(VaultCheckoutResult.Fresh);
            _ = _now(source.WriteBackAsync()).Should().Be(VaultWriteBackResult.Skipped);
            _ = source.DisplayName.Should().Be("a.pku");
            _ = source.IsWorkingCopy.Should().BeFalse();
            _ = source.ConflictLabel.Should().BeNull();
         }
         finally
         {
            if (Directory.Exists(dir))
            {
               Directory.Delete(dir, recursive: true);
            }
         }
      }

      [TestMethod]
      public async Task Rename_NeverOverwritesAndRejectsPaths()
      {
         string dir = Directory.CreateDirectory(Path.Join(Path.GetTempPath(), $"pku-{Guid.NewGuid():N}")).FullName;
         try
         {
            string vault = Path.Join(dir, "old.pku");
            await File.WriteAllTextAsync(vault, "vault");
            await File.WriteAllTextAsync(Path.Join(dir, "taken.pku"), "other");
            PathVaultSource source = new(vault);

            _ = (await source.RenameAsync("taken.pku")).Should().BeFalse();
            _ = (await source.RenameAsync(Path.Join("..", "escape.pku"))).Should().BeFalse();
            _ = (await File.ReadAllTextAsync(Path.Join(dir, "taken.pku"))).Should().Be("other");

            _ = (await source.RenameAsync("new.pku")).Should().BeTrue();
            _ = source.WorkingPath.Should().Be(Path.Join(dir, "new.pku"));
            _ = source.Location.Should().Be(source.WorkingPath);
            _ = File.Exists(vault).Should().BeFalse();
         }
         finally
         {
            Directory.Delete(dir, recursive: true);
         }
      }

      [TestMethod]
      /*
       * Its name and its folder's can come from somebody else: they show with the code of a
       * character that turns the text around. The path stays the one that opens the file.
       */
      public void ShownTexts_HaveTheCodeOfAHiddenCharacter()
      {
         string folder = Path.Join(Path.GetFullPath(Path.GetTempPath()), "a\u202Ereihc");
         string shownFolder = Path.Join(Path.GetFullPath(Path.GetTempPath()), "a[U+202E]reihc");
         string path = Path.Join(folder, "b\u202Ecilbup.pku");

         PathVaultSource source = new(path);

         _ = source.DisplayName.Should().Be("b[U+202E]cilbup.pku");
         _ = source.Location.Should().Be(Path.Join(shownFolder, "b[U+202E]cilbup.pku"));
         _ = source.WorkingPath.Should().Be(path);
         _ = _now(new PathVaultSourceFactory().GetFolderLabelAsync(folder)).Should().Be(shownFolder);
      }

      private static T _now<T>(Task<T> task)
      {
         _ = task.IsCompletedSuccessfully.Should().BeTrue("its callers never wait");
         return task.Result;
      }
   }
}
