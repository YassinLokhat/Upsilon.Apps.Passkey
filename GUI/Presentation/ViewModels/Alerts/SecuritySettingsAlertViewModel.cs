using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using System.Windows.Input;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;


namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts
{
   internal sealed class SecuritySettingsAlertViewModel : ObservableObject, ISingletonDialogViewModel<SecuritySettingsAlertRequest>, ILanguageRefreshable, IDisposable
   {
      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      } = Strings.Format(nameof(Strings.Title_SecuritySettingsAlertsWindow), AppServices.Info.Title);

      public IssueItemViewModel[] Issues
      {
         get;
         private set => SetProperty(ref field, value);
      }

      /// <summary>
      /// Opens the user settings (<see cref="UserSettingsRequest"/>, behind the
      /// host's credentials gate), then closes this view once they are closed.
      /// </summary>
      public ICommand OpenUserSettingsCommand { get; }

      /// <summary>
      /// Opens the application settings (<see cref="AppSettingsRequest"/>), then
      /// closes this view once they are closed.
      /// </summary>
      public ICommand OpenAppSettingsCommand { get; }

      public ICommand OkCommand { get; }

      /// <summary>
      /// Raised by Ok, and once the settings opened by <see cref="OpenUserSettingsCommand"/>
      /// or <see cref="OpenAppSettingsCommand"/> are closed: the host closes the view.
      /// </summary>
      public event EventHandler? CloseRequested;

      /// <summary>Always <c>true</c>: the view was shown.</summary>
      public bool Result => true;

      public SecuritySettingsAlertViewModel()
      {
         OpenUserSettingsCommand = new AsyncRelayCommand(() => _openSettingsAsync(new UserSettingsRequest()));
         OpenAppSettingsCommand = new AsyncRelayCommand(() => _openSettingsAsync(new AppSettingsRequest()));
         OkCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));

         AppServices.Session.Alerts.NotifiedAlertsChanged += _alerts_NotifiedAlertsChanged;

         Issues = _loadIssues();
      }

      public void OnLanguageChanged()
         => _reloadIssues(alsoTitle: true);

      public void Dispose()
      {
         AppServices.Session.Alerts.NotifiedAlertsChanged -= _alerts_NotifiedAlertsChanged;
         CloseRequested = null;
      }

      /// <summary>Nothing to apply: the view lists every security settings issue.</summary>
      public void Apply(SecuritySettingsAlertRequest request)
         => ArgumentNullException.ThrowIfNull(request);

      /// <summary>Calls <see cref="Dispose"/>.</summary>
      public void OnClosed()
         => Dispose();

      // Closed while the settings were open (the session ended): Dispose dropped
      // the handlers, so the view is not closed a second time.
      private async Task _openSettingsAsync(IViewRequest<bool> request)
      {
         _ = await _dialogs.ShowAsync(request).ConfigureAwait(true);
         CloseRequested?.Invoke(this, EventArgs.Empty);
      }

      private static IDialogService _dialogs
         => AppServices.Dialogs ?? throw new InvalidOperationException("No dialog service registered.");

      private void _alerts_NotifiedAlertsChanged(object? sender, EventArgs e)
         => UiThread.Post(() => _reloadIssues(alsoTitle: false));

      private void _reloadIssues(bool alsoTitle)
      {
         Issues = _loadIssues();
         if (alsoTitle)
         {
            Title = Strings.Format(nameof(Strings.Title_SecuritySettingsAlertsWindow), AppServices.Info.Title);
         }
      }

      private static IssueItemViewModel[] _loadIssues()
      {
         SecuritySettingsIssue vaultIssues = SecuritySettingsIssue.None;
         HostSecurityIssue hostIssues = HostSecurityIssue.None;

         foreach (IVaultSecuritySettingsAlert warning in AppServices.Session.Alerts
            .GetNotifiedAlerts(AlertKinds.VaultSecuritySettings)
            .OfType<IVaultSecuritySettingsAlert>())
         {
            vaultIssues |= warning.Issues;
         }

         foreach (IHostSecuritySettingsAlert warning in AppServices.Session.Alerts
            .GetNotifiedAlerts(AlertKinds.HostSecuritySettings)
            .OfType<IHostSecuritySettingsAlert>())
         {
            hostIssues |= warning.Issues;
         }

         return
         [
            .. _vaultItems(vaultIssues),
            .. _hostItems(hostIssues),
         ];
      }

      private static IEnumerable<IssueItemViewModel> _vaultItems(SecuritySettingsIssue issues)
      {
         if (issues.HasFlag(SecuritySettingsIssue.AutoLogoutDisabled))
         {
            yield return new(
               Strings.Label_SecuritySettings_AutoLogoutDisabled,
               Strings.Msg_SecuritySettings_AutoLogoutDisabled);
         }

         if (issues.HasFlag(SecuritySettingsIssue.ClipboardCleaningDisabled))
         {
            yield return new(
               Strings.Label_SecuritySettings_ClipboardCleaningDisabled,
               Strings.Msg_SecuritySettings_ClipboardCleaningDisabled);
         }

         if (issues.HasFlag(SecuritySettingsIssue.QrAutoCloseDisabled))
         {
            yield return new(
               Strings.Label_SecuritySettings_QrAutoCloseDisabled,
               Strings.Msg_SecuritySettings_QrAutoCloseDisabled);
         }

         if (issues.HasFlag(SecuritySettingsIssue.NoAccountLeakCheck))
         {
            yield return new(
               Strings.Label_SecuritySettings_NoAccountLeakCheck,
               Strings.Msg_SecuritySettings_NoAccountLeakCheck);
         }

         if (issues.HasFlag(SecuritySettingsIssue.NoAccountDuplicateCheck))
         {
            yield return new(
               Strings.Label_SecuritySettings_NoAccountDuplicateCheck,
               Strings.Msg_SecuritySettings_NoAccountDuplicateCheck);
         }

         if (issues.HasFlag(SecuritySettingsIssue.NoAccountWeakPasswordCheck))
         {
            yield return new(
               Strings.Label_SecuritySettings_NoAccountWeakPasswordCheck,
               Strings.Msg_SecuritySettings_NoAccountWeakPasswordCheck);
         }

         if (issues.HasFlag(SecuritySettingsIssue.NoAccountUpdateReminder))
         {
            yield return new(
               Strings.Label_SecuritySettings_NoAccountUpdateReminder,
               Strings.Msg_SecuritySettings_NoAccountUpdateReminder);
         }
      }

      private static IEnumerable<IssueItemViewModel> _hostItems(HostSecurityIssue issues)
      {
         if (issues.HasFlag(HostSecurityIssue.IdleLoginDisabled))
         {
            yield return new(
               Strings.Label_SecuritySettings_IdleLoginDisabled,
               Strings.Msg_SecuritySettings_IdleLoginDisabled);
         }

         if (issues.HasFlag(HostSecurityIssue.OfflineLeakFilterUnavailable))
         {
            yield return new(
               Strings.Label_SecuritySettings_OfflineLeakFilterUnavailable,
               Strings.Msg_SecuritySettings_OfflineLeakFilterUnavailable);
         }
      }
   }
}
