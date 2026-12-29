using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class ImportExportUnitTests
   {
      [TestMethod]
      public void Case01_Import_MissingFile()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("missing_import.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ImportFileNotAccessible));

         // Then
         database.User.Services.Should().BeEmpty();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case02_Import_WrongExtension()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"{username}/import.txt", createIfNotExists: true);
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ExtensionFileNotSupported));

         // Then
         database.User.Services.Should().BeEmpty();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case03_Import_NoData()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import_noData.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.NoDataToImport));

         // Then
         database.User.Services.Should().BeEmpty();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case04_Import_ServiceAlreadyExists()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();
         database.User.AddService("Service1");

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.DatabaseSaved(username));
         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ServiceAlreadyExists));

         // Then
         database.User.Services.Count().Should().Be(1);
         database.User.Services.ElementAt(0).Url.Should().BeNull();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case05_ImportBlankService()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import_blankService.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.BlankService));

         // Then
         database.User.Services.Should().BeEmpty();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case06_ImportCSV_OK()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("import.csv");
         string exportFile = UnitTestsHelper.GetTestFilePath($"{username}/export.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         _pushSampleImportItemActivities(expectedActivities, username);
         expectedActivities.Push(ExpectedActivity.ImportSucceeded(username));
         expectedActivities.Push(ExpectedActivity.DatabaseSaved(username));

         // Then
         database.User.Services.Count().Should().Be(2);

         database.User.Services.ElementAt(0).ServiceName.Should().Be("Service0");
         database.User.Services.ElementAt(0).Url.OriginalString.Should().Be("http://service0.xyz");
         database.User.Services.ElementAt(0).Notes.Should().Be("Service0's notes");

         database.User.Services.ElementAt(0).Accounts.Count().Should().Be(2);

         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Label.Should().Be("Account0");
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account0@service0.xyz", "account0_backup@service0.xyz"));
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Password.Should().Be("0000");
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Notes.Should().Be("Service0's Account0's notes");
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).PasswordUpdateReminderDelay.Should().Be(3);

         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Label.Should().Be("Account1");
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account1@service0.xyz", "account1_backup@service0.xyz"));
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Password.Should().Be("1111");
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Notes.Should().Be("Service0's Account1's notes");
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).PasswordUpdateReminderDelay.Should().Be(3);

         database.User.Services.ElementAt(1).ServiceName.Should().Be("Service1");
         database.User.Services.ElementAt(1).Url.OriginalString.Should().Be("http://service1.xyz");
         database.User.Services.ElementAt(1).Notes.Should().Be("Service1's notes");

         database.User.Services.ElementAt(1).Accounts.Count().Should().Be(2);

         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Label.Should().Be("Account0");
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account0@service1.xyz", "account0_backup@service1.xyz"));
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Password.Should().Be("AAAA");
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Notes.Should().Be("Service1's Account0's notes");
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).PasswordUpdateReminderDelay.Should().Be(3);

         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Label.Should().Be("Account1");
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account1@service1.xyz", "account1_backup@service1.xyz"));
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Password.Should().Be("BBBB");
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Notes.Should().Be("Service1's Account1's notes");
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).PasswordUpdateReminderDelay.Should().Be(3);

         // When
         database.ExportToFile(exportFile);
         expectedActivities.Push(ExpectedActivity.ExportStarted(username, exportFile));
         expectedActivities.Push(ExpectedActivity.ExportSucceeded(username));

         // Then
         File.ReadAllText(importFile).Replace("\r", "").Should().Be(File.ReadAllText(exportFile).Replace("\r", ""));

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case07_ImportCSV_MissingHeader()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import_MissingHeader.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.CSVHeadersDontMatch));

         // Then
         database.User.Services.Should().BeEmpty();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case08_ImportCSV_MissingColumn()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import_MissingColumn.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.IncorrectCSVFormat));

         // Then
         database.User.Services.Should().BeEmpty();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case09_ImportJson_OK()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("import.json");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         _pushSampleImportItemActivities(expectedActivities, username);
         expectedActivities.Push(ExpectedActivity.ImportSucceeded(username));
         expectedActivities.Push(ExpectedActivity.DatabaseSaved(username));

         // Then
         database.User.Settings.LogoutTimeout.Should().Be(9);
         database.User.Settings.CleaningClipboardTimeout.Should().Be(99);
         database.User.Settings.ShowPasswordDelay.Should().Be(999);
         database.User.Settings.NumberOfOldPasswordToKeep.Should().Be(9);
         database.User.Settings.NumberOfMonthActivitiesToKeep.Should().Be(9);
         database.User.Settings.AlertsToNotify.ToArray().Should().BeEquivalentTo(
         [
            AlertKinds.PasswordUpdateReminder,
            AlertKinds.DuplicatedPasswords,
            AlertKinds.PasswordLeaked,
         ]);

         database.User.Services.Count().Should().Be(2);

         database.User.Services.ElementAt(0).ServiceName.Should().Be("Service0");
         database.User.Services.ElementAt(0).Url.OriginalString.Should().Be("http://service0.xyz");
         database.User.Services.ElementAt(0).Notes.Should().Be("Service0's notes");

         database.User.Services.ElementAt(0).Accounts.Count().Should().Be(2);

         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Label.Should().Be("Account0");
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account0@service0.xyz", "account0_backup@service0.xyz"));
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Password.Should().Be("0000");
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Notes.Should().Be("Service0's Account0's notes");
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(0).Accounts.ElementAt(0).PasswordUpdateReminderDelay.Should().Be(3);

         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Label.Should().Be("Account1");
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account1@service0.xyz", "account1_backup@service0.xyz"));
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Password.Should().Be("1111");
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Notes.Should().Be("Service0's Account1's notes");
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(0).Accounts.ElementAt(1).PasswordUpdateReminderDelay.Should().Be(3);

         database.User.Services.ElementAt(1).ServiceName.Should().Be("Service1");
         database.User.Services.ElementAt(1).Url.OriginalString.Should().Be("http://service1.xyz");
         database.User.Services.ElementAt(1).Notes.Should().Be("Service1's notes");

         database.User.Services.ElementAt(1).Accounts.Count().Should().Be(2);

         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Label.Should().Be("Account0");
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account0@service1.xyz", "account0_backup@service1.xyz"));
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Password.Should().Be("AAAA");
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Notes.Should().Be("Service1's Account0's notes");
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(1).Accounts.ElementAt(0).PasswordUpdateReminderDelay.Should().Be(3);

         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Label.Should().Be("Account1");
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids("account1@service1.xyz", "account1_backup@service1.xyz"));
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Password.Should().Be("BBBB");
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Notes.Should().Be("Service1's Account1's notes");
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).Options.Should().Be(AccountOption.None);
         database.User.Services.ElementAt(1).Accounts.ElementAt(1).PasswordUpdateReminderDelay.Should().Be(3);

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case10_ImportJson_WrongFormat()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import_WrongFormat.json");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         // When
         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ImportFileDeserializationFailed));

         // Then
         database.User.Services.Should().BeEmpty();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }


      [TestMethod]
      public void Case11_Export_FileAlreadyExists()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import.json");
         string exportFile = UnitTestsHelper.GetTestFilePath($"{username}/export.json", createIfNotExists: true);
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();
         database.ImportFromFile(importFile);

         // When
         database.ExportToFile(exportFile);

         expectedActivities.Push(ExpectedActivity.DatabaseSaved(username));
         expectedActivities.Push(ExpectedActivity.ExportStarted(username, exportFile));
         expectedActivities.Push(ExpectedActivity.ExportFailed(username, ImportExportError.ExportFileAlreadyExists));

         // Then
         File.Exists(exportFile).Should().BeTrue();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }


      [TestMethod]
      public void Case12_Export_FileExtensionNotHandled()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"import.json");
         string exportFile = UnitTestsHelper.GetTestFilePath($"{username}/export.txt");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();
         database.ImportFromFile(importFile);

         // When
         database.ExportToFile(exportFile);

         expectedActivities.Push(ExpectedActivity.DatabaseSaved(username));
         expectedActivities.Push(ExpectedActivity.ExportStarted(username, exportFile));
         expectedActivities.Push(ExpectedActivity.ExportFailed(username, ImportExportError.ExtensionFileNotSupported));

         // Then
         File.Exists(exportFile).Should().BeFalse();

         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Data exported to JSON can be re-imported into a fresh database and yields
       * an equivalent set of services and accounts (a structural round-trip). A
       * plain file comparison is not usable here because the JSON carries the
       * per-item ItemId and password timestamps, which are regenerated on import.
      */
      public void Case13_ImportExportJson_RoundTrip()
      {
         // Given
         string username = UnitTestsHelper.GetUsername();
         string roundTripUsername = $"{username}_roundtrip";
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("import.json");
         string exportFile = UnitTestsHelper.GetTestFilePath($"{username}/export_roundtrip.json");

         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.ClearTestEnvironment(roundTripUsername);

         IDatabase source = UnitTestsHelper.CreateTestDatabase(passkeys);

         // When (import into the source database, then export it back to JSON)
         source.ImportFromFile(importFile).Should().Be(ImportExportError.None);
         source.ExportToFile(exportFile).Should().Be(ImportExportError.None);

         // Then (the exported file can be re-imported into a fresh database)
         IDatabase roundTripped = UnitTestsHelper.CreateTestDatabase(passkeys, roundTripUsername);
         roundTripped.ImportFromFile(exportFile).Should().Be(ImportExportError.None);

         // Then (both databases hold an equivalent set of services and accounts)
         _project(source).Should().BeEquivalentTo(_project(roundTripped));

         // Finally
         source.Close();
         roundTripped.Close();
         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.ClearTestEnvironment(roundTripUsername);
      }

      [TestMethod]
      /*
       * ImportFromFileAsync and ExportToFileAsync drive the same pipeline as the
       * synchronous methods.
      */
      public async Task Case15_ImportExportAsync_RoundTrip()
      {
         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("import.json");
         string exportFile = UnitTestsHelper.GetTestFilePath($"{username}/export_async.json");

         UnitTestsHelper.ClearTestEnvironment();

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         _ = (await database.ImportFromFileAsync(importFile)).Should().Be(ImportExportError.None);
         _ = (await database.ExportToFileAsync(exportFile)).Should().Be(ImportExportError.None);
         _ = File.Exists(exportFile).Should().BeTrue();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * CSV import must seed password history so PasswordExpired works when a
       * reminder delay is set (import only carries the current password).
      */
      public void Case14_ImportCSV_SeedsPasswordHistoryForExpiry()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("import.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         ImportExportError imported = database.ImportFromFile(importFile);
         _ = imported.Should().Be(ImportExportError.None);

         foreach (IAccount account in database.User!.Services.SelectMany(s => s.Accounts))
         {
            account.Passwords.Should().ContainSingle(
               "CSV import supplies only the current password; history must still be seeded");
            account.Passwords.Values.Single().Should().Be(account.Password);

            Account concrete = (Account)account;
            concrete.PasswordUpdateReminderDelay.Should().Be(3);
            Action evaluateExpiry = () => _ = concrete.PasswordExpired;
            evaluateExpiry.Should().NotThrow();
            concrete.PasswordExpired.Should().BeFalse("just-imported passwords are not expired");
         }

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * CSV import detects phone-looking values as PhoneNumber via IdentifierTypeDetector.
      */
      public void Case16_ImportCSV_DetectsPhoneNumber()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"{UnitTestsHelper.GetUsername()}/import_phone.csv", createIfNotExists: true);
         const string phone = "+33 6 12 34 56 78";
         File.WriteAllText(importFile,
            "ServiceName\tServiceUrl\tServiceNotes\tAccountLabel\tIdentifiers\tPassword\tAccountNotes\tAccountOptions\tPasswordUpdateReminderDelay\n" +
            $"\"PhoneService\"\t\"http://phone.test\"\t\"\"\t\"PhoneAccount\"\t\"{phone}\"\t\"secret\"\t\"\"\t\"None\"\t0\n");

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         ImportExportError imported = database.ImportFromFile(importFile);
         _ = imported.Should().Be(ImportExportError.None);

         IAccount account = database.User!.Services.Single().Accounts.Single();
         account.Identifiers.Should().BeEquivalentTo(UnitTestsHelper.Ids(phone));
         account.Identifiers.Single().Type.Should().Be(IdentifierType.PhoneNumber);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The stream overloads (used by SAF on Android) round-trip JSON through a
       * MemoryStream into a fresh database, like the file-based Case13.
      */
      public async Task Case17_ImportExportStreamJson_RoundTrip()
      {
         string username = UnitTestsHelper.GetUsername();
         string roundTripUsername = $"{username}_roundtrip";
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("import.json");

         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.ClearTestEnvironment(roundTripUsername);

         IDatabase source = UnitTestsHelper.CreateTestDatabase(passkeys);
         IDatabase roundTripped = UnitTestsHelper.CreateTestDatabase(passkeys, roundTripUsername);

         using (FileStream input = File.OpenRead(importFile))
         {
            _ = (await source.ImportFromStreamAsync(input, ".json")).Should().Be(ImportExportError.None);
         }

         using MemoryStream exported = new();
         _ = (await source.ExportToStreamAsync(exported, "json")).Should().Be(ImportExportError.None);
         _ = exported.Length.Should().BeGreaterThan(0);

         exported.Position = 0;
         _ = roundTripped.ImportFromStream(exported, "JSON").Should().Be(ImportExportError.None);

         _project(source).Should().BeEquivalentTo(_project(roundTripped));

         source.Close();
         roundTripped.Close();
         UnitTestsHelper.ClearTestEnvironment();
         UnitTestsHelper.ClearTestEnvironment(roundTripUsername);
      }

      [TestMethod]
      /*
       * CSV through a stream: the format comes from the extension argument
       * (case-insensitive, leading dot optional), not from a file name.
      */
      public void Case18_ImportExportStreamCsv_OK()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath("import.csv");
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         using (FileStream input = File.OpenRead(importFile))
         {
            _ = database.ImportFromStream(input, "Csv").Should().Be(ImportExportError.None);
         }

         _ = database.User!.Services.Should().NotBeEmpty();

         using MemoryStream exported = new();
         _ = database.ExportToStream(exported, ".csv").Should().Be(ImportExportError.None);
         exported.Position = 0;
         using StreamReader reader = new(exported);
         _ = reader.ReadToEnd().Should().Contain(database.User.Services.First().ServiceName);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Unsupported formats are refused on both directions and nothing is
       * written to the export stream.
      */
      public void Case19_ImportExportStream_UnsupportedExtension()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         using MemoryStream input = new("x"u8.ToArray());
         _ = database.ImportFromStream(input, "txt").Should().Be(ImportExportError.ExtensionFileNotSupported);

         using MemoryStream output = new();
         _ = database.ExportToStream(output, ".xml").Should().Be(ImportExportError.ExtensionFileNotSupported);
         _ = output.Length.Should().Be(0);

         expectedActivities.Push(new(ActivityEventType.ImportingDataStarted, true, Username: username, FieldName: "formatExtension", FieldValue: ".TXT"));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ExtensionFileNotSupported));
         expectedActivities.Push(new(ActivityEventType.ExportingDataStarted, true, Username: username, FieldName: "formatExtension", FieldValue: ".XML"));
         expectedActivities.Push(ExpectedActivity.ExportFailed(username, ImportExportError.ExtensionFileNotSupported));
         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A seekable stream larger than the import budget is refused before
       * being read; nothing is imported.
      */
      public void Case20_ImportFromStream_TooLarge()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         using OversizedStream input = new(ResourceBudgets.MaxImportFileBytes + 1);
         _ = database.ImportFromStream(input, ".json").Should().Be(ImportExportError.ImportFileTooLarge);
         _ = database.User!.Services.Should().BeEmpty();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A non-seekable stream (SAF provider) cannot report its length: reading
       * stops just past the import budget instead of buffering the whole stream.
      */
      public void Case20b_ImportFromStream_NonSeekableTooLarge_StopsReading()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         using EndlessStream input = new();
         _ = database.ImportFromStream(input, ".json").Should().Be(ImportExportError.ImportFileTooLarge);
         _ = input.BytesRead.Should().BeLessThan(ResourceBudgets.MaxImportFileBytes + (1024 * 1024));
         _ = database.User!.Services.Should().BeEmpty();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * Export into a read-only stream fails with an error code instead of
       * throwing, and argument validation rejects null streams / blank formats.
      */
      public void Case21_ExportToStream_NotWritableAndArgumentChecks()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);

         using MemoryStream readOnly = new([], writable: false);
         _ = database.ExportToStream(readOnly, ".json").Should().Be(ImportExportError.ImportFileNotAccessible);

         Action nullStream = () => database.ExportToStream(null!, ".json");
         Action blankFormat = () => database.ImportFromStream(new MemoryStream(), " ");
         _ = nullStream.Should().Throw<ArgumentNullException>();
         _ = blankFormat.Should().Throw<ArgumentException>();

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An auto-logout closes the vault in the middle of an export: the export is
       * refused as anything else on a closed vault, so that the host can tell why.
      */
      public void Case22_ExportToStream_VaultClosedMeanwhile_IsRefused()
      {
         UnitTestsHelper.ClearTestEnvironment();

         HookSerializationCenter serializationCenter = new();
         IDatabase database = Database.Create(UnitTestsHelper.CryptographyCenter,
            serializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(),
            UnitTestsHelper.GetUsername(),
            UnitTestsHelper.GetRandomStringArray());
         _ = database.User!.AddService("Exported");
         database.Save();

         // The settings come before the services.
         serializationCenter.Serializing = value =>
         {
            if (value is Settings)
            {
               Task.Run(database.Close).Wait();
            }
         };

         using MemoryStream exported = new();
         Action export = () => database.ExportToStream(exported, ".json");
         _ = export.Should().Throw<ObjectDisposedException>();

         UnitTestsHelper.ClearTestEnvironment();
      }

      // Reports a huge length without allocating it, to exercise the size budget.
      private sealed class OversizedStream(long length) : MemoryStream
      {
         public override long Length => length;
      }

      private sealed class EndlessStream : Stream
      {
         public long BytesRead { get; private set; }

         public override bool CanRead => true;
         public override bool CanSeek => false;
         public override bool CanWrite => false;
         public override long Length => throw new NotSupportedException();
         public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

         public override int Read(byte[] buffer, int offset, int count)
         {
            Array.Fill(buffer, (byte)'a', offset, count);
            BytesRead += count;
            return count;
         }

         public override void Flush() { }
         public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
         public override void SetLength(long value) => throw new NotSupportedException();
         public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
      }
      // Sample import.csv / import.json item chain (password ItemUpdated needsReview:false).
      private static void _pushSampleImportItemActivities(Stack<ExpectedActivity> expectedActivities, string username)
      {
         expectedActivities.Push(ExpectedActivity.ItemAdded(false, username: username, fieldValue: "Service0"));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, serviceName: "Service0", fieldName: nameof(IService.Url), fieldValue: "http://service0.xyz"));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, serviceName: "Service0", fieldName: nameof(IService.Notes), fieldValue: string.Empty));

         _pushImportedAccount(expectedActivities, "Service0", "Account0 (account0@service0.xyz, account0_backup@service0.xyz)", "Service0's Account0's notes");
         _pushImportedAccount(expectedActivities, "Service0", "Account1 (account1@service0.xyz, account1_backup@service0.xyz)", "Service0's Account1's notes");

         expectedActivities.Push(ExpectedActivity.ItemAdded(false, username: username, fieldValue: "Service1"));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, serviceName: "Service1", fieldName: nameof(IService.Url), fieldValue: "http://service1.xyz"));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, serviceName: "Service1", fieldName: nameof(IService.Notes), fieldValue: string.Empty));

         _pushImportedAccount(expectedActivities, "Service1", "Account0 (account0@service1.xyz, account0_backup@service1.xyz)", "Service1's Account0's notes");
         _pushImportedAccount(expectedActivities, "Service1", "Account1 (account1@service1.xyz, account1_backup@service1.xyz)", "Service1's Account1's notes");
      }

      [TestMethod]
      public void Case_Import_FileTooLarge()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"{username}/huge_import.json", createIfNotExists: true);
         using (FileStream stream = new(importFile, FileMode.Create, FileAccess.Write))
         {
            stream.SetLength(ResourceBudgets.MaxImportFileBytes + 1);
         }

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ImportFileTooLarge));

         database.User.Services.Should().BeEmpty();
         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      public void Case_ImportJson_RejectsDisabledSecurityTimeouts()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"{username}/disabled_timeouts.json", createIfNotExists: true);
         File.WriteAllText(importFile, """
            {
              "Settings": {
                "LogoutTimeout": 0,
                "CleaningClipboardTimeout": 99,
                "ShowPasswordDelay": 999,
                "NumberOfOldPasswordToKeep": 9,
                "NumberOfMonthActivitiesToKeep": 9,
                "AlertsToNotify": ["PasswordUpdateReminder"]
              },
              "Services": []
            }
            """);

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         int logoutBefore = database.User.Settings.LogoutTimeout;
         Stack<ExpectedActivity> expectedActivities = new();

         ImportExportError imported = database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.SecurityTimeoutsDisabled));

         _ = imported.Should().Be(ImportExportError.SecurityTimeoutsDisabled);
         database.User.Settings.LogoutTimeout.Should().Be(logoutBefore);
         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A setting out of its bounds refuses the whole import: no setting is
       * applied and no service is added, the valid ones of the file included.
      */
      public void Case_ImportJson_RejectsSettingOutOfRange()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"{username}/setting_out_of_range.json", createIfNotExists: true);
         File.WriteAllText(importFile, """
            {
              "Settings": {
                "LogoutTimeout": 7,
                "CleaningClipboardTimeout": 77,
                "ShowPasswordDelay": 777,
                "NumberOfOldPasswordToKeep": 7,
                "NumberOfMonthActivitiesToKeep": -1,
                "AlertsToNotify": ["PasswordUpdateReminder"]
              },
              "Services": [
                {
                  "ServiceName": "ValidService",
                  "Url": "http://valid.xyz",
                  "Notes": "",
                  "Accounts": [
                    {
                      "Label": "Account0",
                      "Identifiers": [ { "Type": "Email", "Value": "account0@valid.xyz" } ],
                      "Password": "0000",
                      "Passwords": {},
                      "Notes": "",
                      "PasswordUpdateReminderDelay": 3,
                      "Options": "None"
                    }
                  ]
                }
              ]
            }
            """);

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         int logoutBefore = database.User.Settings.LogoutTimeout;
         int retentionBefore = database.User.Settings.NumberOfMonthActivitiesToKeep;
         Stack<ExpectedActivity> expectedActivities = new();

         ImportExportError imported = database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ValueOutOfRange));

         _ = imported.Should().Be(ImportExportError.ValueOutOfRange);
         _ = database.User.Settings.LogoutTimeout.Should().Be(logoutBefore);
         _ = database.User.Settings.NumberOfMonthActivitiesToKeep.Should().Be(retentionBefore);
         _ = database.User.Services.Should().BeEmpty();
         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An account's reminder delay out of its bounds refuses the whole import:
       * the valid settings of the same file are not applied either.
      */
      public void Case_ImportJson_RejectsReminderDelayOutOfRange()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"{username}/delay_out_of_range.json", createIfNotExists: true);
         File.WriteAllText(importFile, """
            {
              "Settings": {
                "LogoutTimeout": 7,
                "CleaningClipboardTimeout": 77,
                "ShowPasswordDelay": 777,
                "NumberOfOldPasswordToKeep": 7,
                "NumberOfMonthActivitiesToKeep": 7,
                "AlertsToNotify": ["PasswordUpdateReminder"]
              },
              "Services": [
                {
                  "ServiceName": "ValidService",
                  "Url": "http://valid.xyz",
                  "Notes": "",
                  "Accounts": [
                    {
                      "Label": "Account0",
                      "Identifiers": [ { "Type": "Email", "Value": "account0@valid.xyz" } ],
                      "Password": "0000",
                      "Passwords": {},
                      "Notes": "",
                      "PasswordUpdateReminderDelay": 5000,
                      "Options": "None"
                    }
                  ]
                }
              ]
            }
            """);

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         int logoutBefore = database.User.Settings.LogoutTimeout;
         Stack<ExpectedActivity> expectedActivities = new();

         ImportExportError imported = database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ValueOutOfRange));

         _ = imported.Should().Be(ImportExportError.ValueOutOfRange);
         _ = database.User.Settings.LogoutTimeout.Should().Be(logoutBefore);
         _ = database.User.Services.Should().BeEmpty();
         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      [DataRow(1, "\"Language\": \"\"", "\"Language\": null")]
      [DataRow(2, "\"AlertsToNotify\": []", "\"AlertsToNotify\": null")]
      [DataRow(3, "\"ServiceName\": \"Second\"", "\"ServiceName\": null")]
      [DataRow(4, "\"Notes\": \"of the service\"", "\"Notes\": null")]
      [DataRow(5, "\"Notes\": \"of the account\"", "\"Notes\": null")]
      [DataRow(6, "\"Label\": \"Account0\"", "\"Label\": null")]
      [DataRow(7, "\"Password\": \"0000\"", "\"Password\": null")]
      [DataRow(8, "\"2025-11-28T14:48:28\": \"0000\"", "\"2025-11-28T14:48:28\": null")]
      [DataRow(9, "{ \"2025-11-28T14:48:28\": \"0000\" }", "null")]
      [DataRow(10, "\"Value\": \"account0\"", "\"Value\": null")]
      [DataRow(11, "{ \"Type\": \"Username\", \"Value\": \"account0\" }", "null")]
      [DataRow(12, "[{ \"Type\": \"Username\", \"Value\": \"account0\" }]", "null")]
      [DataRow(13, "\"Accounts\": []", "\"Accounts\": null")]
      [DataRow(14, "{ \"ServiceName\": \"First\", \"Accounts\": [] }", "null")]
      /*
       * A null anywhere in the settings or the services refuses the file before
       * anything changes. Some were imported and saved, and the vault could not be
       * shown any more; others stopped the import halfway. The same file without
       * the null is imported.
      */
      public void Case_ImportJson_RejectsNull(int row, string valid, string withNull)
      {
         const string json = """
            {
              "Settings": {
                "LogoutTimeout": 7,
                "CleaningClipboardTimeout": 30,
                "ShowPasswordDelay": 1000,
                "AlertsToNotify": [],
                "Language": ""
              },
              "Services": [
                { "ServiceName": "First", "Accounts": [] },
                {
                  "ServiceName": "Second",
                  "Notes": "of the service",
                  "Accounts": [
                    {
                      "Label": "Account0",
                      "Identifiers": [{ "Type": "Username", "Value": "account0" }],
                      "Password": "0000",
                      "Passwords": { "2025-11-28T14:48:28": "0000" },
                      "Notes": "of the account"
                    }
                  ]
                }
              ]
            }
            """;

         // Given
         // The rows run at the same time: each needs its own vault.
         string username = $"{UnitTestsHelper.GetUsername()}_{row}";
         UnitTestsHelper.ClearTestEnvironment(username);
         string importFile = UnitTestsHelper.GetTestFilePath($"{username}/null.json", createIfNotExists: true);
         IDatabase database = UnitTestsHelper.CreateTestDatabase(username: username);
         int logoutBefore = database.User.Settings.LogoutTimeout;
         Stack<ExpectedActivity> expectedActivities = new();

         _ = json.Should().Contain(valid);
         File.WriteAllText(importFile, json.Replace(valid, withNull, StringComparison.Ordinal));

         // When
         ImportExportError refused = database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ImportFileDeserializationFailed));

         // Then
         _ = refused.Should().Be(ImportExportError.ImportFileDeserializationFailed);
         _ = database.User.Settings.LogoutTimeout.Should().Be(logoutBefore);
         _ = database.User.Services.Should().BeEmpty();
         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         // When
         File.WriteAllText(importFile, json);

         // Then
         _ = database.ImportFromFile(importFile).Should().Be(ImportExportError.None);
         _ = database.User.Services.Should().HaveCount(2);

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment(username);
      }

      [TestMethod]
      /*
       * A file may hold the settings only, or the services only: the other part is
       * missing, or null.
      */
      public void Case_ImportJson_AcceptsNullPart()
      {
         // Given
         UnitTestsHelper.ClearTestEnvironment();
         string importFile = UnitTestsHelper.GetTestFilePath($"{UnitTestsHelper.GetUsername()}/null_part.json", createIfNotExists: true);
         File.WriteAllText(importFile, """{ "Settings": null, "Services": [{ "ServiceName": "Service0" }] }""");
         IDatabase database = UnitTestsHelper.CreateTestDatabase();

         // When / Then
         _ = database.ImportFromFile(importFile).Should().Be(ImportExportError.None);
         _ = database.User.Services.Should().ContainSingle(x => x.ServiceName == "Service0");

         // Finally
         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * The CSV import checks every row before adding anything: one reminder
       * delay out of its bounds refuses the file.
      */
      public void Case_ImportCSV_RejectsReminderDelayOutOfRange()
      {
         UnitTestsHelper.ClearTestEnvironment();

         string username = UnitTestsHelper.GetUsername();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         string importFile = UnitTestsHelper.GetTestFilePath($"{username}/delay_out_of_range.csv", createIfNotExists: true);
         File.WriteAllText(importFile, string.Join('\n',
            "ServiceName\tServiceUrl\tServiceNotes\tAccountLabel\tIdentifiers\tPassword\tAccountNotes\tAccountOptions\tPasswordUpdateReminderDelay",
            "\"Service0\"\t\"http://service0.xyz\"\t\"\"\t\"Account0\"\t\"account0@service0.xyz\"\t\"0000\"\t\"\"\t\"None\"\t3",
            "\"Service0\"\t\"http://service0.xyz\"\t\"\"\t\"Account1\"\t\"account1@service0.xyz\"\t\"1111\"\t\"\"\t\"None\"\t-1"));

         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         Stack<ExpectedActivity> expectedActivities = new();

         ImportExportError imported = database.ImportFromFile(importFile);

         expectedActivities.Push(ExpectedActivity.ImportStarted(username, importFile));
         expectedActivities.Push(ExpectedActivity.ImportFailed(username, ImportExportError.ValueOutOfRange));

         _ = imported.Should().Be(ImportExportError.ValueOutOfRange);
         _ = database.User.Services.Should().BeEmpty();
         UnitTestsHelper.LastActivitiesShouldMatch(database, [.. expectedActivities]);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      private static void _pushImportedAccount(Stack<ExpectedActivity> expectedActivities, string serviceName, string accountName, string notes)
      {
         expectedActivities.Push(ExpectedActivity.ItemAdded(false, serviceName: serviceName, fieldValue: accountName));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, accountName: accountName, parentName: serviceName, fieldName: nameof(IAccount.Password), fieldValue: string.Empty));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, accountName: accountName, parentName: serviceName, fieldName: nameof(IAccount.Notes), fieldValue: string.Empty));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, accountName: accountName, parentName: serviceName, fieldName: nameof(IAccount.Options), fieldValue: AccountOption.None.ToString()));
         expectedActivities.Push(ExpectedActivity.ItemUpdated(false, accountName: accountName, parentName: serviceName, fieldName: nameof(IAccount.PasswordUpdateReminderDelay), fieldValue: "3"));
      }

      // Projects a database's services/accounts onto the persisted fields only,
      // excluding the regenerated ItemId and password timestamps, so two imports
      // of the same data compare as equivalent.
      private static object _project(IDatabase database)
         => database.User.Services.Select(service => new
         {
            service.ServiceName,
            Url = service.Url?.OriginalString,
            service.Notes,
            Accounts = service.Accounts.Select(account => new
            {
               account.Label,
               Identifiers = account.Identifiers.ToArray(),
               account.Password,
               account.Notes,
               account.Options,
               account.PasswordUpdateReminderDelay,
            }).ToArray(),
         }).ToArray();
   }
}
