using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using System.Windows.Input;
using Upsilon.Apps.Passkey.Interfaces.Models;


namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts
{
   internal sealed class PasskeyQualityAlertViewModel : ObservableObject, ISingletonDialogViewModel<PasskeyQualityAlertRequest>, ILanguageRefreshable, IDisposable
   {
      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      } = Strings.Format(nameof(Strings.Title_PasskeyQualityAlertsWindow), AppServices.Info.Title);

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

      public PasskeyQualityAlertViewModel()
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

      /// <summary>Nothing to apply: the view lists every passkey quality issue.</summary>
      public void Apply(PasskeyQualityAlertRequest request)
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
            Title = Strings.Format(nameof(Strings.Title_PasskeyQualityAlertsWindow), AppServices.Info.Title);
         }
      }

      private static IssueItemViewModel[] _loadIssues()
      {
         List<IssueItemViewModel> items = [];

         foreach (IInsufficientPasskeysAlert warning in AppServices.Session.Alerts
            .GetNotifiedAlerts(AlertKinds.InsufficientPasskeys)
            .OfType<IInsufficientPasskeysAlert>())
         {
            items.Add(new(
               Strings.Label_NotifyInsufficientPasskeys,
               Strings.Format(nameof(Strings.Msg_PasskeyQuality_InsufficientPasskeys), warning.Count, warning.RecommendedMinimum)));
         }

         foreach (IWeakPasskeyAlert warning in AppServices.Session.Alerts
            .GetNotifiedAlerts(AlertKinds.WeakPasskey)
            .OfType<IWeakPasskeyAlert>())
         {
            string indexes = string.Join(", ", warning.PasskeyIndexes.Select(i => i + 1));
            items.Add(new(
               Strings.Label_NotifyWeakPasskey,
               Strings.Format(nameof(Strings.Msg_PasskeyQuality_WeakPasskey), indexes)));
         }

         foreach (IPasskeyLeakedAlert warning in AppServices.Session.Alerts
            .GetNotifiedAlerts(AlertKinds.PasskeyLeaked)
            .OfType<IPasskeyLeakedAlert>())
         {
            string indexes = string.Join(", ", warning.PasskeyIndexes.Select(i => i + 1));
            items.Add(new(
               Strings.Label_NotifyPasskeyLeaked,
               Strings.Format(nameof(Strings.Msg_PasskeyQuality_PasskeyLeaked), indexes)));
         }

         foreach (string accounts in AppServices.Session.Alerts
            .GetNotifiedAlerts(AlertKinds.PasskeyReusedAsAccountPassword)
            .OfType<IPasskeyReuseAlert>()
            .Select(x => string.Join(", ", x.Accounts.Select(a => $"{a.Service} / {a}"))))
         {
            items.Add(new(Strings.Label_NotifyPasskeyReusedAsAccountPassword,
               Strings.Format(nameof(Strings.Msg_PasskeyQuality_PasskeyReused),
               accounts)));
         }

         return [.. items];
      }
   }
}
