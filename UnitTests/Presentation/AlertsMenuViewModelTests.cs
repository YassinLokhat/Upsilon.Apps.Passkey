using FluentAssertions;
using System.ComponentModel;
using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace UnitTests.Presentation
{
   [TestClass]
   [DoNotParallelize]
   public sealed class AlertsMenuViewModelTests
   {
      private static readonly Dictionary<AlertGroup, ICommand> _commands = Enum.GetValues<AlertGroup>()
         .ToDictionary(static group => group, static ICommand (_) => new RelayCommand(static () => { }));

      [TestInitialize]
      public void Initialize()
      {
         LocalizationService.DetectSystemLanguageCode = static () => LocalizationService.DefaultLanguageCode;
         _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);
      }

      [TestCleanup]
      public void Cleanup()
         => _ = LocalizationService.Apply(LocalizationService.DefaultLanguageCode);

      [TestMethod]
      public void Apply_TitleCountsEveryAlert()
      {
         AlertsMenuViewModel menu = _apply(
            new FakeAccountsAlert(AlertKinds.PasswordLeaked, AlertSeverity.Critical, accounts: 2),
            new FakeActivityReviewAlert(AlertSeverity.Info, activities: 3));

         _ = menu.Title.Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertTotal), 5));
      }

      [TestMethod]
      public void Apply_ShowsOnlyTheAreasWithAlerts_InTheirOrder()
      {
         AlertsMenuViewModel menu = _apply(
            new FakeActivityReviewAlert(AlertSeverity.Info, activities: 1),
            new FakeAccountsAlert(AlertKinds.WeakAccountPassword, AlertSeverity.Warning, accounts: 1));

         _ = menu.Sections.Select(static s => s.Header).Should().Equal(Strings.Label_AlertGroupPasswords, Strings.Label_AlertGroupActivity);
         _ = menu.Sections[0].Entries.Select(static e => e.Group).Should().Equal(AlertGroup.WeakPasswords);
         _ = menu.Sections[1].Entries.Select(static e => e.Group).Should().Equal(AlertGroup.ActivityReview);
      }

      [TestMethod]
      public void Apply_SortsRowsBySeverity_KeepingTheDeclaredOrderOnTies()
      {
         // Weak and Expired tie: the menu puts Weak first, where the AlertGroup
         // order (and AlertSummary.OrderedGroups) would put Expired first.
         AlertsMenuViewModel menu = _apply(
            new FakeAccountsAlert(AlertKinds.PasswordLeaked, AlertSeverity.Warning, accounts: 1),
            new FakeAccountsAlert(AlertKinds.WeakAccountPassword, AlertSeverity.Warning, accounts: 1),
            new FakeAccountsAlert(AlertKinds.DuplicatedPasswords, AlertSeverity.Critical, accounts: 2),
            new FakeAccountsAlert(AlertKinds.PasswordUpdateReminder, AlertSeverity.Warning, accounts: 1),
            new FakeInsufficientPasskeysAlert(AlertSeverity.Info),
            new FakeSecuritySettingsAlert(AlertSeverity.Critical, SecuritySettingsIssue.AutoLogoutDisabled));

         _ = menu.Sections.Select(static s => s.Header).Should().Equal(Strings.Label_AlertGroupVault, Strings.Label_AlertGroupPasswords);
         _ = menu.Sections[0].Entries.Select(static e => e.Group).Should().Equal(AlertGroup.SecuritySettings, AlertGroup.PasskeyQuality);
         _ = menu.Sections[1].Entries.Select(static e => e.Group).Should().Equal(
            AlertGroup.DuplicatedPasswords,
            AlertGroup.LeakedPasswords,
            AlertGroup.WeakPasswords,
            AlertGroup.ExpiredPasswords);
         _ = menu.Sections[1].Entries.Select(static e => e.Severity).Should().Equal(
            AlertSeverity.Critical,
            AlertSeverity.Warning,
            AlertSeverity.Warning,
            AlertSeverity.Warning);
         _ = menu.HiddenEntries.Select(static e => e.Group).Should().Equal(AlertGroup.ActivityReview);
      }

      [TestMethod]
      public void Apply_ListsTheRowsWithoutAlertsApart_InTheDeclaredOrder()
      {
         AlertsMenuViewModel menu = _apply(new FakeAccountsAlert(AlertKinds.PasswordLeaked, AlertSeverity.Critical, accounts: 1));

         _ = menu.Sections.Should().ContainSingle().Which.Entries.Select(static e => e.Group).Should().Equal(AlertGroup.LeakedPasswords);
         _ = menu.HiddenEntries.Select(static e => e.Group).Should().Equal(
            AlertGroup.PasskeyQuality,
            AlertGroup.SecuritySettings,
            AlertGroup.WeakPasswords,
            AlertGroup.DuplicatedPasswords,
            AlertGroup.ExpiredPasswords,
            AlertGroup.ActivityReview);
         _ = menu.HiddenEntries.Should().OnlyContain(static e => e.Count == 0);
         _ = menu.HiddenEntries.Single(static e => e.Group == AlertGroup.WeakPasswords).Subtitle.Should().BeNull();
         _ = menu.HiddenEntries.Single(static e => e.Group == AlertGroup.ActivityReview).Subtitle
            .Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertActivitySub), 0));
      }

      [TestMethod]
      public void Apply_WithoutAlerts_ShowsNoArea()
      {
         AlertsMenuViewModel menu = _apply();

         _ = menu.Title.Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertTotal), 0));
         _ = menu.Sections.Should().BeEmpty();
         _ = menu.HiddenEntries.Should().HaveCount(Enum.GetValues<AlertGroup>().Length);
      }

      [TestMethod]
      public void Apply_NamesTheServicesOfPasswordRows_AndCountsTheOthers()
      {
         AlertsMenuViewModel menu = _apply(
            new FakeAccountsAlert(AlertKinds.PasswordLeaked, AlertSeverity.Critical, accounts: 1),
            new FakeAccountsAlert(AlertKinds.WeakAccountPassword, AlertSeverity.Warning, accounts: 1),
            new FakeAccountsAlert(AlertKinds.WeakAccountPassword, AlertSeverity.Warning, accounts: 1),
            new FakeAccountsAlert(AlertKinds.DuplicatedPasswords, AlertSeverity.Warning, accounts: 2),
            new FakeAccountsAlert(AlertKinds.PasswordUpdateReminder, AlertSeverity.Info, accounts: 1),
            new FakeActivityReviewAlert(AlertSeverity.Info, activities: 2),
            new FakeInsufficientPasskeysAlert(AlertSeverity.Warning),
            new FakeSecuritySettingsAlert(AlertSeverity.Warning, SecuritySettingsIssue.AutoLogoutDisabled | SecuritySettingsIssue.QrAutoCloseDisabled));

         Dictionary<AlertGroup, string?> subtitles = _entries(menu).ToDictionary(static e => e.Group, static e => e.Subtitle);

         _ = subtitles[AlertGroup.LeakedPasswords].Should().Be($"{AlertKinds.PasswordLeaked} x1");
         _ = subtitles[AlertGroup.WeakPasswords].Should().Be($"{AlertKinds.WeakAccountPassword} x2");
         _ = subtitles[AlertGroup.DuplicatedPasswords].Should().Be($"{AlertKinds.DuplicatedPasswords} x1");
         _ = subtitles[AlertGroup.ExpiredPasswords].Should().Be($"{AlertKinds.PasswordUpdateReminder} x1");
         _ = subtitles[AlertGroup.ActivityReview].Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertActivitySub), 2));
         _ = subtitles[AlertGroup.PasskeyQuality].Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertPasskeySub), 1));
         _ = subtitles[AlertGroup.SecuritySettings].Should().Be(Strings.FormatCount(nameof(Strings.Msg_AlertSettingsSub), 2));
      }

      [TestMethod]
      public void Apply_TakesEachRowLabelAndCommandFromItsGroup()
      {
         AlertsMenuViewModel menu = _apply();

         _ = _entries(menu).ToDictionary(static e => e.Group, static e => e.Label).Should().Equal(new Dictionary<AlertGroup, string>
         {
            [AlertGroup.LeakedPasswords] = Strings.Label_AlertLeaked,
            [AlertGroup.PasskeyQuality] = Strings.Label_AlertPasskeyQuality,
            [AlertGroup.ExpiredPasswords] = Strings.Label_AlertExpired,
            [AlertGroup.WeakPasswords] = Strings.Label_AlertWeak,
            [AlertGroup.ActivityReview] = Strings.Label_AlertActivity,
            [AlertGroup.DuplicatedPasswords] = Strings.Label_AlertDuplicated,
            [AlertGroup.SecuritySettings] = Strings.Label_AlertSecuritySettings,
         });

         foreach (AlertsMenuEntry entry in _entries(menu))
         {
            _ = entry.Command.Should().BeSameAs(_commands[entry.Group]);
         }
      }

      [TestMethod]
      public void Apply_NotifiesTheBoundProperties()
      {
         AlertsMenuViewModel menu = new();
         List<string?> changed = [];
         menu.PropertyChanged += (object? s, PropertyChangedEventArgs e) => changed.Add(e.PropertyName);
         IAlert[] alerts = [new FakeAccountsAlert(AlertKinds.PasswordLeaked, AlertSeverity.Critical, accounts: 1)];

         menu.Apply(AlertSummary.From(alerts), alerts, _names, _command);

         _ = changed.Should().BeEquivalentTo(
            nameof(AlertsMenuViewModel.Title),
            nameof(AlertsMenuViewModel.Sections),
            nameof(AlertsMenuViewModel.HiddenEntries));
      }

      [TestMethod]
      public void Apply_NullArgument_Throws()
      {
         AlertsMenuViewModel menu = new();
         IAlert[] none = [];

         Action noSummary = () => menu.Apply(null!, none, _names, _command);
         Action noAlerts = () => menu.Apply(AlertSummary.Empty, null!, _names, _command);
         Action noNames = () => menu.Apply(AlertSummary.Empty, none, null!, _command);
         Action noCommands = () => menu.Apply(AlertSummary.Empty, none, _names, null!);

         _ = noSummary.Should().Throw<ArgumentNullException>();
         _ = noAlerts.Should().Throw<ArgumentNullException>();
         _ = noNames.Should().Throw<ArgumentNullException>();
         _ = noCommands.Should().Throw<ArgumentNullException>();
      }

      private static AlertsMenuViewModel _apply(params IAlert[] alerts)
      {
         AlertsMenuViewModel menu = new();
         menu.Apply(AlertSummary.From(alerts), alerts, _names, _command);
         return menu;
      }

      private static IEnumerable<AlertsMenuEntry> _entries(AlertsMenuViewModel menu)
         => menu.Sections.SelectMany(static s => s.Entries).Concat(menu.HiddenEntries);

      /// <summary>Stands for the service names: tells which alerts the row was given.</summary>
      private static string? _names(IEnumerable<IAlert> alerts)
      {
         IAlert[] given = [.. alerts];
         return given.Length == 0 ? null : $"{given[0].Kind} x{given.Length}";
      }

      private static ICommand _command(AlertGroup group) => _commands[group];

      /// <summary>An account alert; only the number of accounts matters to the menu.</summary>
      private sealed class FakeAccountsAlert(string kind, AlertSeverity severity, int accounts) : IAccountsAlert
      {
         public IEnumerable<IAccount> Accounts { get; } = new IAccount[accounts];
         public string Source => AlertKinds.SourceCore;
         public string Kind => kind;
         public AlertSeverity Severity => severity;
      }

      private sealed class FakeActivityReviewAlert(AlertSeverity severity, int activities) : IActivityReviewAlert
      {
         public IEnumerable<IActivity> Activities { get; } = new IActivity[activities];
         public string Source => AlertKinds.SourceCore;
         public string Kind => AlertKinds.ActivityReview;
         public AlertSeverity Severity => severity;
      }

      private sealed class FakeSecuritySettingsAlert(AlertSeverity severity, SecuritySettingsIssue issues) : IVaultSecuritySettingsAlert
      {
         public SecuritySettingsIssue Issues => issues;
         public string Source => AlertKinds.SourceCore;
         public string Kind => AlertKinds.VaultSecuritySettings;
         public AlertSeverity Severity => severity;
      }

      private sealed class FakeInsufficientPasskeysAlert(AlertSeverity severity) : IInsufficientPasskeysAlert
      {
         public int Count => 1;
         public int RecommendedMinimum => 2;
         public string Source => AlertKinds.SourceCore;
         public string Kind => AlertKinds.InsufficientPasskeys;
         public AlertSeverity Severity => severity;
      }
   }
}
