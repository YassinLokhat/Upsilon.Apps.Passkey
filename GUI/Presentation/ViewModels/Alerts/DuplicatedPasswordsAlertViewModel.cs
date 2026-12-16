using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Alerts
{
   internal sealed class DuplicatedPasswordsAlertViewModel : ObservableObject, ISingletonDialogViewModel<DuplicatedPasswordsAlertRequest>, ILanguageRefreshable
   {
      /// <summary>Never raised: the user closes the view.</summary>
      public event EventHandler? CloseRequested
      {
         add { }
         remove { }
      }

      /// <summary>Always <c>true</c>: the view was shown.</summary>
      public bool Result => true;

      public string Title
      {
         get;
         private set => SetProperty(ref field, value);
      } = Strings.Format(nameof(Strings.Title_DuplicatedPasswordsAlerts), AppServices.Info.Title);

      public DuplicatedPasswordAlertViewModel[] Alerts
      {
         get;
         private set => SetProperty(ref field, value);
      }

      public DuplicatedPasswordAlertViewModel? SelectedAlert
      {
         get;
         set => SetProperty(ref field, value);
      }

      public DuplicatedPasswordsAlertViewModel()
      {
         Alerts = _loadAlerts();
         SelectedAlert = Alerts.FirstOrDefault();
      }

      /// <summary>Nothing to apply: the view lists every duplicated password.</summary>
      public void Apply(DuplicatedPasswordsAlertRequest request)
         => ArgumentNullException.ThrowIfNull(request);

      /// <summary>Nothing to release.</summary>
      public void OnClosed()
      {
      }

      public void OnLanguageChanged()
      {
         Title = Strings.Format(nameof(Strings.Title_DuplicatedPasswordsAlerts), AppServices.Info.Title);

         DuplicatedPasswordAlertViewModel? previous = SelectedAlert;
         Alerts = _loadAlerts();
         SelectedAlert = previous is not null
            ? Alerts.FirstOrDefault(w => w.Accounts.Length == previous.Accounts.Length
               && ReferenceEquals(w.Accounts.FirstOrDefault()?.Account, previous.Accounts.FirstOrDefault()?.Account))
              ?? Alerts.FirstOrDefault()
            : Alerts.FirstOrDefault();
      }

      private static DuplicatedPasswordAlertViewModel[] _loadAlerts()
         => [.. AppServices.Session.Alerts
            .GetNotifiedAlerts(AlertKinds.DuplicatedPasswords)
            .OfType<IAccountsAlert>()
            .Select(x => new DuplicatedPasswordAlertViewModel(x))];
   }
}
