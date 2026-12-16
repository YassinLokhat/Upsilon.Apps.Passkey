using System.Windows.Input;
using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   /// <summary>One row of the alerts menu.</summary>
   /// <param name="Group">Alert group the row opens.</param>
   /// <param name="Label">Row text.</param>
   /// <param name="Subtitle">Plain-language detail: the services concerned, or a count.</param>
   /// <param name="Severity">Highest severity in the group.</param>
   /// <param name="Count">Alerts in the group; a row without alerts is not shown.</param>
   /// <param name="Command">Opens the alerts of the group.</param>
   internal sealed record AlertsMenuEntry(AlertGroup Group, string Label, string? Subtitle, AlertSeverity Severity, int Count, ICommand Command);

   /// <summary>A titled area of the alerts menu and its rows.</summary>
   /// <param name="Header">Area title (vault protection, passwords, activity).</param>
   /// <param name="Entries">Rows of the area.</param>
   internal sealed record AlertsMenuSection(string Header, IReadOnlyList<AlertsMenuEntry> Entries);

   /// <summary>
   /// Content of the alerts menu: a title ("20 alerts"), then one section per
   /// area holding its rows with alerts, critical first, then warning, then
   /// info; equal severity keeps the declared order. Rows without alerts are in
   /// <see cref="HiddenEntries"/>.
   /// </summary>
   internal sealed class AlertsMenuViewModel : ObservableObject
   {
      private static readonly (Func<string> Header, AlertGroup[] Groups)[] _layout =
      [
         (static () => Strings.Label_AlertGroupVault, [AlertGroup.PasskeyQuality, AlertGroup.SecuritySettings]),
         (static () => Strings.Label_AlertGroupPasswords, [AlertGroup.LeakedPasswords, AlertGroup.WeakPasswords, AlertGroup.DuplicatedPasswords, AlertGroup.ExpiredPasswords]),
         (static () => Strings.Label_AlertGroupActivity, [AlertGroup.ActivityReview]),
      ];

      /// <summary>Menu title: the number of alerts.</summary>
      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      } = string.Empty;

      /// <summary>Areas with at least one alert, in display order.</summary>
      public IReadOnlyList<AlertsMenuSection> Sections
      {
         get;
         private set => SetProperty(ref field, value);
      } = [];

      /// <summary>Rows without alerts, in the declared order.</summary>
      public IReadOnlyList<AlertsMenuEntry> HiddenEntries
      {
         get;
         private set => SetProperty(ref field, value);
      } = [];

      /// <summary>Rebuilds the menu from <paramref name="summary"/>.</summary>
      /// <param name="summary">Counts and severities per group.</param>
      /// <param name="alerts">The alerts <paramref name="summary"/> was made from.</param>
      /// <param name="serviceNames">
      /// Subtitle of a password row from its alerts: the services concerned, or
      /// <c>null</c>. The other rows show a count.
      /// </param>
      /// <param name="commandFor">Command that opens the alerts of a group.</param>
      public void Apply(
         AlertSummary summary,
         IReadOnlyCollection<IAlert> alerts,
         Func<IEnumerable<IAlert>, string?> serviceNames,
         Func<AlertGroup, ICommand> commandFor)
      {
         ArgumentNullException.ThrowIfNull(summary);
         ArgumentNullException.ThrowIfNull(alerts);
         ArgumentNullException.ThrowIfNull(serviceNames);
         ArgumentNullException.ThrowIfNull(commandFor);

         AlertsMenuEntry Entry(AlertGroup group)
         {
            AlertGroupSummary counts = summary[group];
            return new(group, _label(group), _subtitle(group, counts.Count, alerts, serviceNames), counts.Severity, counts.Count, commandFor(group));
         }

         AlertsMenuSection[] all =
         [
            .. _layout.Select(area => new AlertsMenuSection(area.Header(), [.. area.Groups.Select(Entry)])),
         ];

         Title = Strings.FormatCount(nameof(Strings.Msg_AlertTotal), summary.TotalCount);
         Sections =
         [
            .. all
               .Where(static section => section.Entries.Any(static entry => entry.Count > 0))
               .Select(static section => section with
               {
                  Entries = [.. section.Entries.Where(static entry => entry.Count > 0).OrderByDescending(static entry => entry.Severity)],
               }),
         ];
         HiddenEntries = [.. all.SelectMany(static section => section.Entries).Where(static entry => entry.Count == 0)];
      }

      private static string _label(AlertGroup group) => group switch
      {
         AlertGroup.LeakedPasswords => Strings.Label_AlertLeaked,
         AlertGroup.PasskeyQuality => Strings.Label_AlertPasskeyQuality,
         AlertGroup.ExpiredPasswords => Strings.Label_AlertExpired,
         AlertGroup.WeakPasswords => Strings.Label_AlertWeak,
         AlertGroup.ActivityReview => Strings.Label_AlertActivity,
         AlertGroup.DuplicatedPasswords => Strings.Label_AlertDuplicated,
         _ => Strings.Label_AlertSecuritySettings,
      };

      private static string? _subtitle(
         AlertGroup group,
         int count,
         IReadOnlyCollection<IAlert> alerts,
         Func<IEnumerable<IAlert>, string?> serviceNames) => group switch
      {
         AlertGroup.LeakedPasswords => serviceNames(_ofKind(alerts, AlertKinds.PasswordLeaked)),
         AlertGroup.PasskeyQuality => Strings.FormatCount(nameof(Strings.Msg_AlertPasskeySub), count),
         AlertGroup.ExpiredPasswords => serviceNames(_ofKind(alerts, AlertKinds.PasswordUpdateReminder)),
         AlertGroup.WeakPasswords => serviceNames(_ofKind(alerts, AlertKinds.WeakAccountPassword)),
         AlertGroup.ActivityReview => Strings.FormatCount(nameof(Strings.Msg_AlertActivitySub), count),
         AlertGroup.DuplicatedPasswords => serviceNames(_ofKind(alerts, AlertKinds.DuplicatedPasswords)),
         _ => Strings.FormatCount(nameof(Strings.Msg_AlertSettingsSub), count),
      };

      private static IAlert[] _ofKind(IReadOnlyCollection<IAlert> alerts, string kind)
         => [.. alerts.Where(alert => alert.Kind == kind)];
   }
}
