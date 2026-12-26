using System.Text;
using FluentAssertions;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class FolderNamesTests
   {
      private const int MAX_FILE_NAME_BYTES = 255;

      private static readonly DateTimeOffset _now = new(2026, 12, 23, 14, 5, 33, TimeSpan.Zero);

      // 200 bytes, the longest name the app works with.
      private static readonly string _longestName = $"{new string('é', 98)}.pku";

      [TestMethod]
      /*
       * Every name derived from the longest vault name the app accepts fits in a file
       * system, those Core gives the private copy included.
       */
      public void Case01_LongestName_FitsTheFileSystem()
      {
         _ = FolderNames.IsUsable(_longestName).Should().BeTrue();
         _ = FolderNames.IsUsable($"é{_longestName}").Should().BeFalse();

         string[] derived =
         [
            FolderNames.Part(_longestName, _now),
            FolderNames.Previous(_longestName, _now),
            FolderNames.Conflict(_longestName, _now),
            $"{_longestName}.{Guid.NewGuid():N}.tmp",
         ];
         _ = derived.Should().OnlyContain(name => Encoding.UTF8.GetByteCount(name) <= MAX_FILE_NAME_BYTES);
      }

      [TestMethod]
      /*
       * A conflict copy changed on both sides again: its copy has one label, the last one.
       */
      public void Case02_ConflictOfAConflict_KeepsOneLabel()
      {
         string first = FolderNames.Conflict("vault.pku", _now);
         _ = first.Should().Be("vault (conflict 2026-12-23 14-05-33).pku");

         string second = FolderNames.Conflict(first, _now.AddDays(1));
         _ = second.Should().Be("vault (conflict 2026-12-24 14-05-33).pku");
         _ = FolderNames.ConflictLabel(second).Should().Be("(conflict 2026-12-24 14-05-33).pku");
         _ = FolderNames.ConflictLabel("vault.pku").Should().BeNull();
      }

      [TestMethod]
      /*
       * The conflict copy of a vault with the longest name is a vault to open like any
       * other: its name is cut, between two characters.
       */
      public void Case03_ConflictOfTheLongestName_CanBeOpened()
      {
         string conflict = FolderNames.Conflict(_longestName, _now);

         _ = FolderNames.IsUsable(conflict).Should().BeTrue();
         _ = conflict.Should().StartWith("é").And.EndWith("é (conflict 2026-12-23 14-05-33).pku");
      }

      [TestMethod]
      /*
       * What is not a vault's name: another kind of file, no name at all, a path, a name
       * a file system could not hold.
       */
      [DataRow("vault.pku", true)]
      [DataRow("Vault.PKU", true)]
      [DataRow("vault (previous 2026-12-23 14-05-33).pku", true)]
      [DataRow("vault (new 2026-12-23 14-05-33).part", false)]
      [DataRow("notes.txt", false)]
      [DataRow(".pku", false)]
      [DataRow("a/b.pku", false)]
      [DataRow(@"a\b.pku", false)]
      [DataRow("a\nb.pku", false)]
      [DataRow(null, false)]
      public void Case04_OnlyPlainVaultNamesAreUsable(string? name, bool expected)
         => _ = FolderNames.IsUsable(name).Should().Be(expected);

      [TestMethod]
      /*
       * An unfinished write is told from the vault it was for: the name before the label is
       * compared whole, and without its case.
       */
      public void Case05_PartIsMatchedToItsVault()
      {
         string part = FolderNames.Part("vault.pku", _now);

         _ = part.Should().Be("vault (new 2026-12-23 14-05-33).part");
         _ = FolderNames.IsPartOf(part, "Vault.pku").Should().BeTrue();
         _ = FolderNames.IsPartOf(part, "vault (new.pku").Should().BeFalse();
         _ = FolderNames.IsPartOf(part, "vaul.pku").Should().BeFalse();
         _ = FolderNames.IsPartOf("vault (new).part", "vault.pku").Should().BeFalse();
      }
   }
}
