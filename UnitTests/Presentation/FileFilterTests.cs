using FluentAssertions;
using System.Collections;
using System.Globalization;
using System.Resources;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class FileFilterTests
   {
      [TestInitialize]
      public void Initialize()
      {
         LocalizationService.DetectSystemLanguageCode = static () => LocalizationService.DefaultLanguageCode;
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
      }

      [TestCleanup]
      public void Cleanup()
      {
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
         AppServices.Reset();
      }

      [TestMethod]
      public void Parse_ReadsEachLabelWithItsExtensions()
      {
         IReadOnlyList<FileFilter> filters = FileFilter.Parse("Passkey vault|*.pku|Data|*.json;*.CSV");

         _ = filters.Select(f => f.Label).Should().Equal("Passkey vault", "Data");
         _ = filters[0].Extensions.Should().Equal(".pku");
         _ = filters[1].Extensions.Should().Equal(".json", ".CSV");
      }

      [TestMethod]
      public void AllExtensions_KeepsTheFirstOfEachExtension_IgnoringCase()
      {
         IReadOnlyList<FileFilter> filters = FileFilter.Parse("CSV|*.CSV|Tab|*.csv;*.tsv|JSON|*.json");

         _ = FileFilter.AllExtensions(filters).Should().Equal(".CSV", ".tsv", ".json");
      }

      [TestMethod]
      [DataRow("")]
      [DataRow("Label")]
      [DataRow("Label|*.a|Other")]
      [DataRow("|*.a")]
      [DataRow("   |*.a")]
      [DataRow("Label|")]
      [DataRow("Label|*.a;")]
      [DataRow("Label|*.")]
      [DataRow("Label|.pku")]
      [DataRow("Label|vault.pku")]
      [DataRow("Label|*.*")]
      [DataRow("Label|*.tar.gz")]
      [DataRow("Label|*.p u")]
      [DataRow("Label|*.pkü")]
      public void Parse_RejectsAMalformedFilter(string filter)
      {
         Action parse = () => FileFilter.Parse(filter);

         _ = parse.Should().Throw<FormatException>();
      }

      [TestMethod]
      public void NullArguments_AndABlankLabel_AreRejected()
      {
         Action parse = () => FileFilter.Parse(null!);
         Action allExtensions = () => FileFilter.AllExtensions(null!);
         Action noExtensions = () => _ = new FileFilter("Label", null!);
         Action blankLabel = () => _ = new FileFilter(" ", [".pku"]);

         _ = parse.Should().Throw<ArgumentNullException>();
         _ = allExtensions.Should().Throw<ArgumentNullException>();
         _ = noExtensions.Should().Throw<ArgumentNullException>();
         _ = blankLabel.Should().Throw<ArgumentException>();
      }

      [TestMethod]
      [DataRow("")]
      [DataRow(".")]
      [DataRow("pku")]
      [DataRow("*.pku")]
      [DataRow(".p u")]
      [DataRow(".tar.gz")]
      [DataRow(".pkü")]
      public void Constructor_RejectsAnythingButADotFollowedByLettersOrDigits(string extension)
      {
         Action create = () => _ = new FileFilter("Label", [".pku", extension]);

         _ = create.Should().Throw<ArgumentException>().WithParameterName("extensions");
      }

      [TestMethod]
      public void Constructor_RejectsNoExtension_OrANullOne()
      {
         Action none = () => _ = new FileFilter("Label", []);
         Action nullOne = () => _ = new FileFilter("Label", [".pku", null!]);

         _ = none.Should().Throw<ArgumentException>().WithParameterName("extensions");
         _ = nullOne.Should().Throw<ArgumentException>().WithParameterName("extensions");
      }

      [TestMethod]
      public void Constructor_KeepsACopyOfTheExtensions()
      {
         List<string> extensions = [".pku"];
         FileFilter filter = new("Label", extensions);

         extensions[0] = ".json";
         extensions.Add(".csv");

         _ = filter.Extensions.Should().Equal(".pku");
      }

      /// <summary>
      /// Every file filter resource parses in every shipped language, with the
      /// extensions of the neutral one: a translation changes the labels only.
      /// <c>Filter_All</c> is the "All" choice of list filters, not a file filter.
      /// </summary>
      [TestMethod]
      public void FilterResources_ParseInEveryShippedLanguage_WithTheNeutralExtensions()
      {
         ResourceManager manager = new(
            "Upsilon.Apps.Passkey.GUI.Presentation.Localization.Strings",
            typeof(Strings).Assembly);
         using ResourceSet? neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true);
         _ = neutral.Should().NotBeNull();

         string[] keys = [.. neutral!.Cast<DictionaryEntry>()
            .Select(e => (string)e.Key)
            .Where(k => k.StartsWith("Filter_", StringComparison.Ordinal) && k != nameof(Strings.Filter_All))
            .Order(StringComparer.Ordinal)];
         Dictionary<string, string[]> neutralExtensions = keys.ToDictionary(k => k, k => _extensions(neutral.GetString(k)!));

         _ = neutralExtensions[nameof(Strings.Filter_Pku)].Should().Equal(".pku");
         _ = neutralExtensions[nameof(Strings.Filter_Json)].Should().Equal(".json");
         _ = neutralExtensions[nameof(Strings.Filter_Csv)].Should().Equal(".csv");
         _ = neutralExtensions[nameof(Strings.Filter_CsvExport)].Should().Equal(".csv");

         foreach (AppLanguage language in LocalizationService.Shipped)
         {
            _ = LocalizationService.Apply(language.Code);

            foreach (string key in keys)
            {
               _ = _extensions(Strings.Get(key)).Should().Equal(neutralExtensions[key], $"{key} in '{language.Code}'");
            }
         }
      }

      [TestMethod]
      public async Task PathFileExchange_Filters_ParseInEveryShippedLanguage()
      {
         FakeDialogService dialogs = new();
         PathFileExchange exchange = new(dialogs);
         string[] read = [".json", ".csv", ".pku"];
         string[] written = [".csv"];

         foreach (AppLanguage language in LocalizationService.Shipped)
         {
            _ = LocalizationService.Apply(language.Code);

            _ = await exchange.OpenReadAsync("Import", read);
            _ = await exchange.OpenWriteAsync("Export", "vault", ".csv");

            _ = FileFilter.Parse(dialogs.LastOpenFilter!).Select(f => f.Extensions.Single()).Should().Equal(read, language.Code);
            _ = _extensions(dialogs.LastSaveFilter!).Should().Equal(written, language.Code);
         }
      }

      private static string[] _extensions(string filter)
         => [.. FileFilter.AllExtensions(FileFilter.Parse(filter))];
   }
}
