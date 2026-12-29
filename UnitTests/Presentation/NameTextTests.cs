using FluentAssertions;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Names of files and folders that somebody else may have chosen: what does not show, or
   /// turns the text around, shows as its code.
   /// </summary>
   [TestClass]
   public sealed class NameTextTests
   {
      private const int SEED = 7;

      [TestMethod]
      [DataRow("")]
      [DataRow("vault.pku")]
      [DataRow("My vault (conflict 2026-12-23 12-00-00).pku")]
      [DataRow("[2026] U+202E.pku")]
      [DataRow("Été à Noël.pku")]
      [DataRow("E\u0301te\u0301.pku")]
      [DataRow("Vie\u0323\u0302t.pku")]
      [DataRow("\u1019\u103C\u103E\u1031\u102C\u1004\u1037\u103A.pku")]
      [DataRow("خزنة.pku")]
      [DataRow("כספת.pku")]
      [DataRow("金庫.pku")]
      [DataRow("🔑.pku")]
      /*
       * Names as people write them, in any script, with accents written as marks too.
       */
      public void Case01_UsualNames_AreUnchanged(string name) => _ = NameText.Show(name).Should().Be(name);

      [TestMethod]
      [DataRow("a\u202Ecilbup.pku", "a[U+202E]cilbup.pku")]
      [DataRow("a\u2066b\u2069c", "a[U+2066]b[U+2069]c")]
      [DataRow("a\u200Bb", "a[U+200B]b")]
      [DataRow("a\u200Fb", "a[U+200F]b")]
      [DataRow("a\u00ADb", "a[U+00AD]b")]
      [DataRow("a\tb\r\nc", "a[U+0009]b[U+000D][U+000A]c")]
      [DataRow("a\u2028b\u2029c", "a[U+2028]b[U+2029]c")]
      [DataRow("a\u00A0b\u3000c", "a[U+00A0]b[U+3000]c")]
      [DataRow("a\uE000b", "a[U+E000]b")]
      [DataRow("a\u0378b", "a[U+0378]b")]
      [DataRow("a\u034Fb", "a[U+034F]b")]
      [DataRow("a\u1160b\u3164c\uFFA0d", "a[U+1160]b[U+3164]c[U+FFA0]d")]
      [DataRow("a\u17B4b", "a[U+17B4]b")]
      [DataRow("a\u180Bb", "a[U+180B]b")]
      [DataRow("a\u2800b", "a[U+2800]b")]
      [DataRow("a\uFE0Fb", "a[U+FE0F]b")]
      [DataRow("a\U000E0041b", "a[U+E0041]b")]
      [DataRow("a\U000E0100b", "a[U+E0100]b")]
      [DataRow("a\uFFFCb", "a[U+FFFC]b")]
      [DataRow("a\U00013441b\U00013442c", "a[U+13441]b[U+13442]c")]
      [DataRow("a\U00016FE4b", "a[U+16FE4]b")]
      [DataRow("a\U0001D159b", "a[U+1D159]b")]
      /*
       * Marks that turn the text around, characters without a shape, spaces that look like
       * another one: each shows as its code, where it is.
       */
      public void Case02_HiddenCharacters_ShowTheirCode(string name, string shown) => _ = NameText.Show(name).Should().Be(shown);

      [TestMethod]
      [DataRow(" a b ", "[U+0020]a b[U+0020]")]
      [DataRow(" ", "[U+0020]")]
      [DataRow("a[U+202E]b", "a[U+005B]U+202E]b")]
      /*
       * A space does not show at either end. A name that writes a code itself does not pass for
       * the character.
       */
      public void Case03_EdgeSpacesAndCodes_CannotPass(string name, string shown) => _ = NameText.Show(name).Should().Be(shown);

      [TestMethod]
      /*
       * Half of a character that takes two units: a file can have such a name on Windows.
       */
      public void Case04_LoneSurrogate_ShowsItsCode()
      {
         _ = NameText.Show("a\uD83D.pku").Should().Be("a[U+D83D].pku");
         _ = NameText.Show("\uDD11\uD83D").Should().Be("[U+DD11][U+D83D]");
      }

      [TestMethod]
      /*
       * Two names that differ never look the same, however they mix codes, hidden characters,
       * marks and spaces.
       */
      public void Case05_NamesThatDiffer_LookDifferent()
      {
         string[] pieces = ["a", " ", "[", "]", "U", "+", "[U+", "202E", "0020", "005B", "\u202E", "\u200B", "\u0301", "\uD83D", "\uDD11", "\U0001F511"];
         Random random = new(SEED);
         HashSet<string> names = new(StringComparer.Ordinal);
         for (int i = 0; i < 20_000; i++)
         {
            _ = names.Add(string.Concat(random.GetItems(pieces, random.Next(1, 6))));
         }

         IEnumerable<string> alike = names
            .GroupBy(NameText.Show, StringComparer.Ordinal)
            .Where(static group => group.Count() > 1)
            .Select(static group => group.Key);

         _ = names.Should().HaveCountGreaterThan(5_000);
         _ = alike.Should().BeEmpty();
      }

      [TestMethod]
      /*
       * An accent is drawn on the character before it, which can be the text around the name or
       * a code, and dozens of them cover the lines next to it: those show as their codes.
       */
      public void Case06_MarksWithoutALetter_ShowTheirCode()
      {
         _ = NameText.Show("\u0301a").Should().Be("[U+0301]a");
         _ = NameText.Show("a\u202E\u0338\u20DDb").Should().Be("a[U+202E][U+0338][U+20DD]b");
         _ = NameText.Show($"a{new string('\u0301', 10)}b").Should().Be($"a{new string('\u0301', 8)}[U+0301][U+0301]b");
      }

      [TestMethod]
      /*
       * A path too, with its separators as they are.
       */
      public void Case07_Path_ShowsTheCodesOfItsFolders()
         => _ = NameText.Show("C:\\My vaults\\a\u202Ereihc\\b.pku").Should().Be("C:\\My vaults\\a[U+202E]reihc\\b.pku");
   }
}
