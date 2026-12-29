using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using UnitTests.Presentation.Fakes;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace UnitTests.Presentation
{
   /// <summary>
   /// Localized accessors and the enum / activity formatting helpers built on them.
   /// </summary>
   [TestClass]
   [DoNotParallelize]
   public sealed class LocalizationHelpersTests
   {
      private static readonly string[] _accountKinds =
      [
         AlertKinds.PasswordUpdateReminder,
         AlertKinds.PasswordLeaked,
         AlertKinds.WeakAccountPassword,
         AlertKinds.PasskeyReusedAsAccountPassword,
      ];

      private static readonly string[] _allKinds =
      [
         AlertKinds.ActivityReview,
         AlertKinds.PasswordUpdateReminder,
         AlertKinds.DuplicatedPasswords,
         AlertKinds.PasswordLeaked,
         AlertKinds.VaultSecuritySettings,
         AlertKinds.HostSecuritySettings,
         AlertKinds.InsufficientPasskeys,
         AlertKinds.WeakPasskey,
         AlertKinds.PasskeyLeaked,
         AlertKinds.WeakAccountPassword,
         AlertKinds.PasskeyReusedAsAccountPassword,
      ];

      [TestInitialize]
      public void Initialize()
      {
         LocalizationService.DetectSystemLanguageCode = static () => LocalizationService.DefaultLanguageCode;
         LocalizationService.Apply(LocalizationService.DefaultLanguageCode, forceRefresh: true);
      }

      [TestCleanup]
      public void Cleanup()
         => LocalizationService.Apply(LocalizationService.DefaultLanguageCode, forceRefresh: true);

      [TestMethod]
      /*
       * Every typed accessor resolves to a real resource in every shipped
       * language: a renamed or missing key would fall back to the key itself.
      */
      public void Case01_EveryStringAccessor_ResolvesInEveryShippedLanguage()
      {
         PropertyInfo[] accessors = typeof(Strings)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(string))
            .ToArray();
         _ = accessors.Should().NotBeEmpty();

         foreach (AppLanguage language in LocalizationService.Shipped)
         {
            LocalizationService.Apply(language.Code, forceRefresh: true);

            foreach (PropertyInfo accessor in accessors)
            {
               string value = (string)accessor.GetValue(null)!;
               _ = value.Should().NotBeNullOrWhiteSpace($"{accessor.Name} in {language.Code}");
               _ = value.Should().NotBe(accessor.Name, $"{accessor.Name} must exist in {language.Code}");
            }
         }
      }

      [TestMethod]
      /*
       * Unknown keys fall back to the key name, neutral lookups ignore the UI
       * culture, and placeholder names are recognised in either language.
      */
      public void Case02_Lookups_FallBackAndRecognisePlaceholders()
      {
         _ = Strings.Get("No_Such_Key").Should().Be("No_Such_Key");
         _ = Strings.GetNeutral("No_Such_Key").Should().Be("No_Such_Key");
         _ = Strings.GetNeutral(nameof(Strings.Filter_All)).Should().Be(Strings.Filter_All);

         _ = Strings.IsPlaceholderName(string.Empty, nameof(Strings.Filter_All)).Should().BeFalse();
         _ = Strings.IsPlaceholderName(Strings.Filter_All + " 2", nameof(Strings.Filter_All)).Should().BeTrue();
         _ = Strings.IsPlaceholderName("zzz", nameof(Strings.Filter_All)).Should().BeFalse();

         string english = Strings.Filter_All;
         LocalizationService.Apply(_satellite().Code, forceRefresh: true);
         _ = Strings.IsPlaceholderName(english + " 3", nameof(Strings.Filter_All)).Should().BeTrue();
      }

      [TestMethod]
      /*
       * Activity event types round-trip through their readable label; an
       * unknown label is rejected.
      */
      public void Case03_ActivityEventTypes_RoundTripThroughReadableLabels()
      {
         foreach (ActivityEventType eventType in Enum.GetValues<ActivityEventType>())
         {
            string readable = eventType.ToReadableString();
            _ = EnumHelper.ActivityEventTypeFromReadableString(readable).Should().Be(eventType);
         }

         Action unknown = () => EnumHelper.ActivityEventTypeFromReadableString("not an event");
         _ = unknown.Should().Throw<InvalidOperationException>();
      }

      [TestMethod]
      /*
       * Alert kinds map to their notify labels; the four account-password kinds
       * round-trip and the empty filter means all of them.
      */
      public void Case04_AlertKinds_MapToLabelsAndAccountFilters()
      {
         _ = EnumHelper.ToReadableAlertKind(null).Should().Be(Strings.Filter_All);
         _ = EnumHelper.ToReadableAlertKind("Custom").Should().Be("Custom");

         foreach (string kind in _allKinds)
         {
            _ = EnumHelper.ToReadableAlertKind(kind).Should().NotBe(kind);
         }

         _ = EnumHelper.AccountPasswordKindFromReadableString(Strings.Filter_All).Should().Be(EnumHelper.AccountPasswordFilterAll);
         foreach (string kind in _accountKinds)
         {
            _ = EnumHelper.AccountPasswordKindFromReadableString(EnumHelper.ToReadableAlertKind(kind)).Should().Be(kind);
            _ = EnumHelper.MatchesAccountPasswordKindFilter(kind, null).Should().BeTrue();
            _ = EnumHelper.MatchesAccountPasswordKindFilter(kind, kind).Should().BeTrue();
         }

         _ = EnumHelper.MatchesAccountPasswordKindFilter(AlertKinds.DuplicatedPasswords, EnumHelper.AccountPasswordFilterAll).Should().BeFalse();
         _ = EnumHelper.MatchesAccountPasswordKindFilter(AlertKinds.PasswordLeaked, AlertKinds.WeakAccountPassword).Should().BeFalse();

         Action unknown = () => EnumHelper.AccountPasswordKindFromReadableString("not a kind");
         _ = unknown.Should().Throw<InvalidOperationException>();
      }

      [TestMethod]
      /*
       * Stored enum names in activity field values are shown localized: account
       * options, alert kinds (flags or JSON array), theme, language and errors.
      */
      public void Case05_FieldValues_AreLocalized()
      {
         _ = EnumDisplayHelper.FormatFieldValue("Options", null).Should().BeEmpty();
         _ = EnumDisplayHelper.FormatFieldValue("Options", " ").Should().Be(" ");
         _ = EnumDisplayHelper.FormatFieldValue("Other", "raw").Should().Be("raw");

         _ = EnumDisplayHelper.FormatFieldValue("Options", "None").Should().Be(Strings.EnumValue_None);
         _ = EnumDisplayHelper.FormatFieldValue(nameof(AccountOption), "WarnIfPasswordLeaked, WarnIfDuplicatedPassword, WarnIfWeakPassword")
            .Should().Be(string.Join(", ", Strings.Label_WarnPasswordLeak, Strings.Label_WarnDuplicatedPassword, Strings.Label_WarnWeakPassword));
         _ = EnumDisplayHelper.FormatFieldValue("Options", "Unknown").Should().Be("EnumValue_AccountOption_Unknown");

         _ = EnumDisplayHelper.FormatFieldValue("AlertsToNotify", "[]").Should().Be(Strings.EnumValue_None);
         _ = EnumDisplayHelper.FormatFieldValue("AlertsToNotify", "[ ]").Should().Be(Strings.EnumValue_None);
         string json = "[" + string.Join(",", _allKinds.Select(k => $"\"{k}\"")) + ",\"Custom\"]";
         string labels = EnumDisplayHelper.FormatFieldValue("AlertsToNotify", json);
         _ = labels.Split(", ").Should().HaveCount(_allKinds.Length + 1);
         _ = labels.Should().Contain(Strings.Label_NotifyPasskeyLeaked).And.Contain("EnumValue_AlertKind_Custom");
         _ = EnumDisplayHelper.FormatFieldValue("AlertsToNotify", "WeakPasskey, PasskeyLeaked")
            .Should().Be($"{Strings.Label_NotifyWeakPasskey}, {Strings.Label_NotifyPasskeyLeaked}");

         _ = EnumDisplayHelper.FormatFieldValue("Theme", "Dark").Should().NotBeNullOrEmpty();
         _ = EnumDisplayHelper.FormatFieldValue("Language", "fr").Should().NotBeNullOrEmpty();
         _ = EnumDisplayHelper.FormatFieldValue("errorLog", nameof(ImportExportError.NoDataToImport)).Should().NotBe(nameof(ImportExportError.NoDataToImport));
      }

      [TestMethod]
      /*
       * Item activity sentences cover the user, service and account variants;
       * an activity with no owner name is rejected.
      */
      public void Case06_ActivitySentences_CoverEveryOwner()
      {
         FakeActivity user = new() { Username = "alice", FieldName = "Username", FieldValue = "bob" };
         FakeActivity userCleared = new() { Username = "alice", FieldName = "Username" };
         FakeActivity service = new() { ServiceName = "Mail", FieldName = "Url", FieldValue = "https://mail" };
         FakeActivity serviceCleared = new() { ServiceName = "Mail", FieldName = "Url" };
         FakeActivity account = new() { AccountName = "Work", ParentName = "Mail", FieldName = "Label", FieldValue = "Home" };
         FakeActivity accountCleared = new() { AccountName = "Work", ParentName = "Mail", FieldName = "Label" };
         FakeActivity orphan = new() { FieldName = "Label", FieldValue = "x" };

         foreach (FakeActivity activity in new[] { user, userCleared, service, serviceCleared, account, accountCleared })
         {
            _ = StringsHelper.ComputeItemUpdatedStrings(activity).Should().NotBeNullOrWhiteSpace();
         }

         _ = StringsHelper.ComputeItemUpdatedStrings(user).Should().Contain("bob");
         _ = StringsHelper.ComputeItemUpdatedStrings(service).Should().Contain("https://mail");
         _ = StringsHelper.ComputeItemUpdatedStrings(account).Should().Contain("Home");

         _ = StringsHelper.ComputeItemAddedStrings(user).Should().Contain("alice");
         _ = StringsHelper.ComputeItemAddedStrings(service).Should().Contain("Mail");
         _ = StringsHelper.ComputeItemItemDeletedStrings(user).Should().Contain("alice");
         _ = StringsHelper.ComputeItemItemDeletedStrings(service).Should().Contain("Mail");
         _ = StringsHelper.ComputeUserLoggedOutStrings(userCleared).Should().Contain("alice");
         _ = StringsHelper.ComputeUserLoggedOutStrings(user).Should().Contain("alice");

         Action updated = () => StringsHelper.ComputeItemUpdatedStrings(orphan);
         Action added = () => StringsHelper.ComputeItemAddedStrings(orphan);
         Action deleted = () => StringsHelper.ComputeItemItemDeletedStrings(orphan);
         _ = updated.Should().Throw<InvalidOperationException>();
         _ = added.Should().Throw<InvalidOperationException>();
         _ = deleted.Should().Throw<InvalidOperationException>();
      }

      [TestMethod]
      /*
       * UiThread runs inline on the UI thread (or without a dispatcher) and
       * marshals through the dispatcher otherwise.
      */
      public void Case07_UiThread_MarshalsOnlyOffTheUiThread()
      {
         AppServices.Reset();
         try
         {
            int calls = 0;
            UiThread.Post(() => calls++);
            UiThread.Send(() => calls++);
            _ = calls.Should().Be(2);

            RecordingDispatcher dispatcher = new() { OnUiThread = false };
            AppServices.Ui = dispatcher;
            UiThread.Post(() => calls++);
            UiThread.Send(() => calls++);
            _ = dispatcher.Posted.Should().Be(1);
            _ = dispatcher.Sent.Should().Be(1);
            _ = calls.Should().Be(4);

            dispatcher.OnUiThread = true;
            UiThread.Post(() => calls++);
            UiThread.Send(() => calls++);
            _ = dispatcher.Posted.Should().Be(1);
            _ = dispatcher.Sent.Should().Be(1);
            _ = calls.Should().Be(6);

            Action nullPost = () => UiThread.Post(null!);
            Action nullSend = () => UiThread.Send(null!);
            _ = nullPost.Should().Throw<ArgumentNullException>();
            _ = nullSend.Should().Throw<ArgumentNullException>();
         }
         finally
         {
            AppServices.Reset();
         }
      }

      [TestMethod]
      /*
       * Navigation requests are forwarded to subscribers with the item id.
      */
      public void Case08_NavigationService_RaisesItemRequested()
      {
         NavigationService navigation = new();
         string? requested = null;
         navigation.ItemRequested += (_, e) => requested = e.ItemId;

         navigation.RequestItem("item-42");

         _ = requested.Should().Be("item-42");
      }

      [TestMethod]
      /*
       * What the user reads after a write to their folder: nothing when all went well, the
       * file that holds their changes when there are two, and why it failed otherwise. A
       * folder's own failures say what to do.
       */
      public void Case09_WriteBacks_SayWhatTheUserHasToKnow()
      {
         _ = WriteBackText.Describe(VaultWriteBackResult.Written).Should().BeEmpty();
         _ = WriteBackText.Describe(VaultWriteBackResult.Skipped).Should().BeEmpty();
         _ = WriteBackText.Describe(VaultWriteBackResult.Restored).Should().Be(Strings.Login_WriteBackRestored);
         _ = WriteBackText.Describe(VaultWriteBackResult.SourceMissing).Should().Be(Strings.Login_WriteBackSourceMissing);
         _ = WriteBackText.Describe(VaultWriteBackResult.SourceChanged).Should().Be(Strings.Login_WriteBackSourceChanged);
         _ = WriteBackText.Describe(VaultWriteBackResult.WorkingCopyDamaged).Should().Be(Strings.Login_WorkingCopyDamaged);
         _ = WriteBackText.Describe(VaultWriteBackResult.WorkingCopyDamaged, "(label).pku").Should().Contain("(label).pku")
            .And.StartWith(Strings.Login_WorkingCopyDamaged);
         _ = WriteBackText.Describe(VaultWriteBackResult.Conflict, "(label).pku").Should().Contain("(label).pku");
         _ = WriteBackText.Describe(VaultWriteBackResult.SourceDamaged, "(label).pku").Should().Contain("(label).pku")
            .And.NotBe(WriteBackText.Describe(VaultWriteBackResult.Conflict, "(label).pku"));
         _ = WriteBackText.Describe(VaultWriteBackResult.Failed).Should().Be(Strings.Login_WriteBackFailed);

         (VaultFolderIssue Issue, string Text)[] issues =
         [
            (VaultFolderIssue.AccessLost, Strings.Error_FolderAccessLost),
            (VaultFolderIssue.NotFound, Strings.Error_VaultNotInFolder),
            (VaultFolderIssue.Failed, Strings.Error_FolderUnreachable),
         ];
         foreach ((VaultFolderIssue issue, string text) in issues)
         {
            VaultFolderException failure = new(issue);
            _ = ErrorText.Describe(failure).Should().Be(text);
            _ = WriteBackText.Describe(VaultWriteBackResult.Failed, failure: failure).Should().EndWith(text);
         }
      }

      [TestMethod]
      /*
       * Several messages make one text: those that are empty, or already there, are left
       * out. One that ends with a reason has no full stop, and gets one before the next.
       */
      public void Case10_SeveralMessages_MakeOneText()
      {
         _ = WriteBackText.Join().Should().BeEmpty();
         _ = WriteBackText.Join(string.Empty, "One.", string.Empty, "One.", "Two").Should().Be("One. Two");
         _ = WriteBackText.Join("Failed: no access", "Look!", "Sure?", "Wait…", "End").Should()
            .Be("Failed: no access. Look! Sure? Wait… End");
      }

      [TestMethod]
      /*
       * Someone else's version is next to the vault, except when the vault went to another
       * folder: the message then names the folder where that version stays.
       */
      public void Case11_OtherVersion_SaysWhereItIs()
      {
         const string LABEL = "(label).pku";
         _ = WriteBackText.DescribeOther(null).Should().BeEmpty();
         _ = WriteBackText.DescribeOther(null, "Former").Should().BeEmpty();
         _ = WriteBackText.DescribeOther(LABEL).Should().Be(Strings.Format(nameof(Strings.Login_OtherVersionKept), LABEL));
         _ = WriteBackText.DescribeOther(LABEL, "Former").Should().Contain(LABEL).And.Contain("\"Former\"");
      }

      [TestMethod]
      /*
       * Whatever a vault can throw while it is read or written is told: a damaged one as
       * such, one that is too big without details. What nobody foresaw is not hidden.
       */
      public void Case12_VaultFailures_AreExpected_AndDescribed()
      {
         Exception[] damages =
         [
            new InvalidDataException(),
            new JsonException(),
            new CorruptedSourceException(),
            new NullValueException(),
         ];
         foreach (Exception damage in damages)
         {
            _ = SaveFailureText.IsExpected(damage).Should().BeTrue();
            _ = SaveFailureText.DescribeReason(damage).Should().Be(Strings.Error_InvalidVault);
         }

         _ = SaveFailureText.IsExpected(new InsufficientMemoryException()).Should().BeTrue();
         _ = SaveFailureText.DescribeReason(new InsufficientMemoryException()).Should().Be(Strings.Error_Unexpected);
         _ = SaveFailureText.IsExpected(new FormatException()).Should().BeFalse();
      }

      private static AppLanguage _satellite()
         => LocalizationService.Shipped.First(l =>
            !string.Equals(l.Code, LocalizationService.DefaultLanguageCode, StringComparison.OrdinalIgnoreCase));

      private sealed class RecordingDispatcher : Upsilon.Apps.Passkey.GUI.Presentation.Ports.IUiDispatcher
      {
         public bool OnUiThread { get; set; }

         public int Posted { get; private set; }

         public int Sent { get; private set; }

         public void Post(Action action)
         {
            Posted++;
            action();
         }

         public void Send(Action action)
         {
            Sent++;
            action();
         }

         public T Send<T>(Func<T> func) => func();

         public bool CheckAccess() => OnUiThread;
      }

      private sealed class FakeActivity : IActivity
      {
         public DateTime DateTime { get; init; } = DateTime.Now;

         public string ItemId { get; init; } = "id";

         public string? Username { get; init; }

         public string? ServiceName { get; init; }

         public string? AccountName { get; init; }

         public string? FieldName { get; init; }

         public string? FieldValue { get; init; }

         public string? ParentName { get; init; }

         public ActivityEventType EventType { get; init; }

         public bool NeedsReview { get; set; }
      }
   }
}
