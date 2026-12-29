using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.Core.Utils
{
   /// <summary>
   /// JSON and CSV import/export. Files are plaintext by design;
   /// CSV cells are JSON-encoded so commas and quotes in notes survive.
   /// Import accepts comma- or tab-delimited rows; export writes tabs.
   /// </summary>
   internal static class ImportExportHelper
   {
      private enum Headers
      {
         ServiceName,
         ServiceUrl,
         ServiceNotes,
         AccountLabel,
         Identifiers,
         Password,
         AccountNotes,
         AccountOptions,
         PasswordUpdateReminderDelay,
      }

      // CSV cells are primitives / enums only — no in-memory secret wrappers.
      private static readonly JsonSerializerOptions _csvCellOptions = new()
      {
         Converters = { new JsonStringEnumConverter() },
      };

      private static string _jsonSerialize<T>(T obj)
         => JsonSerializer.Serialize(obj, _csvCellOptions);

      private static T _jsonDeserializeAs<T>(string json)
         => JsonSerializer.Deserialize<T>(json, _csvCellOptions) ?? throw new NullValueException();

      public static ImportExportError ImportCSV(this IDatabase database, string importContent)
      {
         List<Service> services = [];

         try
         {
            string[] csvLines = [.. importContent.Split('\n').Select(x => x.Replace("\r", "", StringComparison.Ordinal)).Where(x => !string.IsNullOrWhiteSpace(x))];

            string[] headers = CSVHelper.SplitTabOrCommaDelimited(csvLines[0]);

            Dictionary<Headers, int> headersIndexes = [];

            headersIndexes[Headers.ServiceName] = headers.IndexOf(Headers.ServiceName.ToString());
            headersIndexes[Headers.ServiceUrl] = headers.IndexOf(Headers.ServiceUrl.ToString());
            headersIndexes[Headers.ServiceNotes] = headers.IndexOf(Headers.ServiceNotes.ToString());
            headersIndexes[Headers.AccountLabel] = headers.IndexOf(Headers.AccountLabel.ToString());
            headersIndexes[Headers.Identifiers] = headers.IndexOf(Headers.Identifiers.ToString());
            headersIndexes[Headers.Password] = headers.IndexOf(Headers.Password.ToString());
            headersIndexes[Headers.AccountNotes] = headers.IndexOf(Headers.AccountNotes.ToString());
            headersIndexes[Headers.AccountOptions] = headers.IndexOf(Headers.AccountOptions.ToString());
            headersIndexes[Headers.PasswordUpdateReminderDelay] = headers.IndexOf(Headers.PasswordUpdateReminderDelay.ToString());

            if (headersIndexes.Values.Any(x => x == -1))
            {
               return ImportExportError.CSVHeadersDontMatch;
            }

            Service? service = null;

            for (int i = 1; i < csvLines.Length; i++)
            {
               string[] csvColumns = CSVHelper.SplitTabOrCommaDelimited(csvLines[i]);
               string serviceName = _jsonDeserializeAs<string>(csvColumns[headersIndexes[Headers.ServiceName]]);
               string serviceUrl = _jsonDeserializeAs<string>(csvColumns[headersIndexes[Headers.ServiceUrl]]);
               string serviceNotes = _jsonDeserializeAs<string>(csvColumns[headersIndexes[Headers.ServiceNotes]]);
               string accountLabel = _jsonDeserializeAs<string>(csvColumns[headersIndexes[Headers.AccountLabel]]);
               string identifiers = _jsonDeserializeAs<string>(csvColumns[headersIndexes[Headers.Identifiers]]);
               string password = _jsonDeserializeAs<string>(csvColumns[headersIndexes[Headers.Password]]);
               string accountNotes = _jsonDeserializeAs<string>(csvColumns[headersIndexes[Headers.AccountNotes]]);
               AccountOption accountOptions = _jsonDeserializeAs<AccountOption>(csvColumns[headersIndexes[Headers.AccountOptions]]);
               int passwordUpdateReminderDelay = _jsonDeserializeAs<int>(csvColumns[headersIndexes[Headers.PasswordUpdateReminderDelay]]);

               if (service is null
                  || service.ServiceName != serviceName)
               {
                  service = new()
                  {
                     ServiceName = serviceName,
                     Url = serviceUrl,
                     Notes = serviceNotes,
                  };

                  services.Add(service);
               }

               Account account = new()
               {
                  Label = accountLabel,
                  Identifiers = [.. identifiers.Split('|')
                     .Select(x => x.Trim())
                     .Where(x => !string.IsNullOrWhiteSpace(x))
                     .Select(x => new Identifier(IdentifierTypeDetector.Detect(x), x))],
                  Password = password,
                  Notes = accountNotes,
                  Options = accountOptions,
                  PasswordUpdateReminderDelay = passwordUpdateReminderDelay
               };

               service.Accounts.Add(account);
            }
         }
         catch (Exception ex) when (
            ex is IndexOutOfRangeException
            or JsonException
            or FormatException
            or ArgumentException
            or NullValueException)
         {
            return ImportExportError.IncorrectCSVFormat;
         }

         return services.Count == 0 ? ImportExportError.NoDataToImport : _importServices(database, services);
      }

      public static ImportExportError ImportJson(this IDatabase database, string importContent)
      {
         ImportExportData data;

         try
         {
            if (_hasNullInside(importContent))
            {
               return ImportExportError.ImportFileDeserializationFailed;
            }

            data = database.SerializationCenter.Deserialize<ImportExportData>(importContent);
         }
         catch (JsonException)
         {
            return ImportExportError.ImportFileDeserializationFailed;
         }
         catch (NullValueException)
         {
            return ImportExportError.ImportFileDeserializationFailed;
         }

         return _importData(database, data);
      }

      // An export never writes null, and the vault has no use for it: a note or an
      // identifier that is null stops whatever reads it next. Read from the text,
      // so that no field, list or password history is forgotten. Only the two
      // parts of the file may be null, as they may be missing.
      private static bool _hasNullInside(string json)
      {
         Utf8JsonReader reader = new(Encoding.UTF8.GetBytes(json));

         while (reader.Read())
         {
            if (reader.TokenType == JsonTokenType.Null
               && reader.CurrentDepth > 1)
            {
               return true;
            }
         }

         return false;
      }

      private static ImportExportError _importData(IDatabase database, ImportExportData data)
      {
         // Check everything before changing anything: a refused import leaves
         // the vault as it was.
         ImportExportError error = data.Settings is null
            ? ImportExportError.None
            : _checkSettings(data.Settings);

         if (error == ImportExportError.None
            && data.Services is not null)
         {
            error = _checkServices(database, data.Services);
         }

         if (error != ImportExportError.None)
         {
            return error;
         }

         if (data.Settings is not null
            && database.User is not null)
         {
            data.Settings.User = (User)database.User;
            database.User.Settings = data.Settings;
         }

         if (data.Services is not null)
         {
            _addServices(database, data.Services);
         }

         return ImportExportError.None;
      }

      private static ImportExportError _checkSettings(Settings settings)
      {
         // Refuse imports that disable session exposure controls. Users may still
         // set these to 0 in the UI (alerts fire); crafted JSON must not bypass that.
         if (settings.LogoutTimeout == 0
            || settings.CleaningClipboardTimeout == 0
            || settings.ShowPasswordDelay == 0)
         {
            return ImportExportError.SecurityTimeoutsDisabled;
         }

         return _inRange(settings.LogoutTimeout, ISettings.MaxLogoutTimeout)
            && _inRange(settings.CleaningClipboardTimeout, ISettings.MaxCleaningClipboardTimeout)
            && _inRange(settings.ShowPasswordDelay, ISettings.MaxShowPasswordDelay)
            && _inRange(settings.NumberOfOldPasswordToKeep, ISettings.MaxNumberOfOldPasswordToKeep)
            && _inRange(settings.NumberOfMonthActivitiesToKeep, ISettings.MaxNumberOfMonthActivitiesToKeep)
            ? ImportExportError.None
            : ImportExportError.ValueOutOfRange;
      }

      private static ImportExportError _importServices(IDatabase database, List<Service> services)
      {
         ImportExportError error = _checkServices(database, services);

         if (error == ImportExportError.None)
         {
            _addServices(database, services);
         }

         return error;
      }

      private static ImportExportError _checkServices(IDatabase database, List<Service> services)
      {
         if (database.User is null)
         {
            throw new NullValueException(nameof(database.User));
         }

         if (services.Count == 0)
         {
            return ImportExportError.None;
         }

         Service? s0 = services.FirstOrDefault(x => database.User.Services.Any(y => y.ServiceName == x.ServiceName));
         if (s0 is not null)
         {
            return ImportExportError.ServiceAlreadyExists;
         }

         s0 = services.FirstOrDefault(x => string.IsNullOrWhiteSpace(x.ServiceName));
         if (s0 is not null)
         {
            return ImportExportError.BlankService;
         }

         return services
            .SelectMany(x => x.Accounts)
            .All(x => _inRange(x.PasswordUpdateReminderDelay, IAccount.MaxPasswordUpdateReminderDelay))
            ? ImportExportError.None
            : ImportExportError.ValueOutOfRange;
      }

      private static bool _inRange(int value, int max) => value >= 0 && value <= max;

      // Callers check the services first (_checkServices).
      private static void _addServices(IDatabase database, List<Service> services)
      {
         if (database.User is null)
         {
            throw new NullValueException(nameof(database.User));
         }

         foreach (Service s in services)
         {
            IService service = database.User.AddService(s.ServiceName);
            service.Url = ServiceUrlHelper.TryCreateAllowedUri(s.Url, out Uri? allowedUrl)
               ? allowedUrl
               : null;
            service.Notes = s.Notes;

            foreach (Account a in s.Accounts)
            {
               IAccount account = ((Service)service).AddAccount(a.Label, a.Identifiers, a.Password, a.Passwords);
               account.Notes = a.Notes;
               account.Options = a.Options;
               account.PasswordUpdateReminderDelay = a.PasswordUpdateReminderDelay;
            }
         }
      }

      public static ImportExportError ExportCSV(this Database database, string filePath)
      {
         string content = database.BuildExportCsv();
         File.WriteAllText(filePath, content);
         return ImportExportError.None;
      }

      public static ImportExportError ExportJson(this Database database, string filePath)
      {
         string content = database.BuildExportJson();
         File.WriteAllText(filePath, content);
         return ImportExportError.None;
      }

      public static string BuildExportCsv(this Database database)
      {
         // Read once: an auto-logout can come at any time.
         User user = database.User ?? throw new NullValueException(nameof(database.User));
         StringBuilder sb = new(string.Join("\t", Enum.GetNames<Headers>()) + "\n");

         foreach (Service service in user.Services)
         {
            string serviceLine = $"{_jsonSerialize(service.ServiceName.Trim())}\t" +
               $"{_jsonSerialize(service.Url.Trim())}\t" +
               $"{_jsonSerialize(service.Notes.Trim())}\t";

            foreach (Account account in service.Accounts)
            {
               string identifiers = string.Join("|", account.Identifiers
                  .Select(x => x.Value)
                  .Where(x => !string.IsNullOrWhiteSpace(x)));

               _ = sb.Append(serviceLine);
               _ = sb.Append(CultureInfo.InvariantCulture, $"{_jsonSerialize(account.Label.Trim())}\t" +
                  $"{_jsonSerialize(identifiers)}\t" +
                  $"{_jsonSerialize(account.Password.Trim())}\t" +
                  $"{_jsonSerialize(account.Notes.Trim())}\t" +
                  $"{_jsonSerialize(account.Options)}\t" +
                  $"{_jsonSerialize(account.PasswordUpdateReminderDelay)}\n");
            }
         }

         return sb.ToString();
      }

      public static string BuildExportJson(this Database database)
      {
         User user = database.User ?? throw new NullValueException(nameof(database.User));
         ImportExportData data = new()
         {
            Settings = user.Settings.CloneWith(database.SerializationCenter),
            Services = [.. user.Services],
         };

         return database.SerializationCenter.Serialize(data);
      }
   }

   internal class ImportExportData
   {
      public Settings? Settings { get; set; }
      public List<Service>? Services { get; set; }
   }
}
