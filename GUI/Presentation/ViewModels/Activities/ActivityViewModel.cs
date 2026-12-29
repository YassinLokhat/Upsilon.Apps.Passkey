using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using System.Windows.Input;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Activities
{
   internal sealed class ActivityViewModel : ObservableObject
   {
      public readonly IActivity Activity;
      public string DateTime => Activity.DateTime.ToString(Strings.Activity_DateTimeFormat, System.Globalization.CultureInfo.InvariantCulture);
      public string EventType => Activity.EventType.ToReadableString();
      public string Message => _buildMessage(Activity);
      public bool NeedsReview
      {
         get => Activity.NeedsReview;
         set
         {
            if (Activity.NeedsReview != value)
            {
               Activity.NeedsReview = value;
               OnPropertyChanged(nameof(NeedsReview));
               OnPropertyChanged(nameof(NeedsReviewString));
            }
         }
      }
      public string NeedsReviewString => NeedsReview ? Strings.Label_NeedsReview : Strings.Label_Reviewed;

      public ICommand GoToCommand { get; }

      /// <summary>
      /// Copies <see cref="Message"/>, cleared after the vault's clipboard delay: it can
      /// quote identifiers.
      /// </summary>
      public ICommand CopyCommand { get; }

      public ActivityViewModel(IActivity activity)
      {
         Activity = activity;
         GoToCommand = new RelayCommand(() => AppServices.Navigation.RequestItem(Activity.ItemId));
         CopyCommand = new RelayCommand(() => ClipboardPolicy.Copy(Message));
      }

      public bool MeetsConditions(DateTime fromDateFilter, DateTime toDateFilter, ActivityEventType eventType, string searchCriteria, bool needsReview)
      {
         bool fromDateMatches = fromDateFilter > System.DateTime.Now.Date || Activity.DateTime.Date >= fromDateFilter;
         bool toDateMatches = toDateFilter > System.DateTime.Now.Date || Activity.DateTime.Date <= toDateFilter;
         bool eventTypeMatches = eventType == ActivityEventType.None || Activity.EventType == eventType;
         bool needsReviewMatches = !needsReview || Activity.NeedsReview;

         bool itemIdMatches = string.IsNullOrEmpty(Activity.ItemId)
                  && !string.IsNullOrEmpty(AppServices.Session.User?.ItemId)
                  && searchCriteria == AppServices.Session.User?.ItemId;

         bool searchCriteriaMatches = itemIdMatches
               || Activity.ItemId == searchCriteria
               || Message.Contains(searchCriteria, StringComparison.OrdinalIgnoreCase);

         return fromDateMatches
            && toDateMatches
            && eventTypeMatches
            && needsReviewMatches
            && searchCriteriaMatches;
      }

      /// <summary>
      /// Builds the Activities grid Message column from <see cref="IActivity"/> fields.
      /// Uses <c>Activity_*</c> templates (not <c>EnumValue_ActivityEventType_*</c>, which are short filter labels).
      /// </summary>
      private static string _buildMessage(IActivity activity)
      {
         string message = activity.EventType switch
         {
            ActivityEventType.MergeAndSaveThenRemoveAutoSaveFile => Strings.Format(nameof(Strings.Activity_MergeAndSaveThenRemoveAutoSaveFile), activity.Username),
            ActivityEventType.MergeWithoutSavingAndKeepAutoSaveFile => Strings.Format(nameof(Strings.Activity_MergeWithoutSavingAndKeepAutoSaveFile), activity.Username),
            ActivityEventType.DontMergeAndRemoveAutoSaveFile => Strings.Format(nameof(Strings.Activity_DontMergeAndRemoveAutoSaveFile), activity.Username),
            ActivityEventType.DontMergeAndKeepAutoSaveFile => Strings.Format(nameof(Strings.Activity_DontMergeAndKeepAutoSaveFile), activity.Username),
            ActivityEventType.DatabaseCreated => Strings.Format(nameof(Strings.Activity_DatabaseCreated), activity.Username),
            ActivityEventType.DatabaseOpened => Strings.Format(nameof(Strings.Activity_DatabaseOpened), activity.Username),
            ActivityEventType.DatabaseSaved => Strings.Format(nameof(Strings.Activity_DatabaseSaved), activity.Username),
            ActivityEventType.DatabaseClosed => Strings.Format(nameof(Strings.Activity_DatabaseClosed), activity.Username),
            ActivityEventType.LoginSessionTimeoutReached => Strings.Format(nameof(Strings.Activity_LoginSessionTimeoutReached), activity.Username),
            ActivityEventType.LoginFailed => Strings.Format(nameof(Strings.Activity_LoginFailed), activity.Username, activity.FieldValue),
            ActivityEventType.UserLoggedIn => Strings.Format(nameof(Strings.Activity_UserLoggedIn), activity.Username),
            ActivityEventType.UserLoggedOut => StringsHelper.ComputeUserLoggedOutStrings(activity),
            ActivityEventType.ImportingDataStarted => Strings.Format(nameof(Strings.Activity_ImportingDataStarted), _shownFile(activity)),
            ActivityEventType.ImportingDataSucceeded => Strings.Activity_ImportingDataSucceeded,
            ActivityEventType.ImportingDataFailed => Strings.Format(
               nameof(Strings.Activity_ImportingDataFailed),
               EnumDisplayHelper.FormatFieldValue(activity.FieldName, activity.FieldValue)),
            ActivityEventType.ExportingDataStarted => Strings.Format(nameof(Strings.Activity_ExportingDataStarted), _shownFile(activity)),
            ActivityEventType.ExportingDataSucceeded => Strings.Activity_ExportingDataSucceeded,
            ActivityEventType.ExportingDataFailed => Strings.Format(
               nameof(Strings.Activity_ExportingDataFailed),
               EnumDisplayHelper.FormatFieldValue(activity.FieldName, activity.FieldValue)),
            ActivityEventType.ItemUpdated => StringsHelper.ComputeItemUpdatedStrings(activity),
            ActivityEventType.ItemAdded => StringsHelper.ComputeItemAddedStrings(activity),
            ActivityEventType.ItemDeleted => StringsHelper.ComputeItemItemDeletedStrings(activity),
            ActivityEventType.ActivityLogTampered => Strings.Format(nameof(Strings.Activity_ActivityLogTampered), activity.Username),
            ActivityEventType.AutoSaveDiscarded => Strings.Format(nameof(Strings.Activity_AutoSaveDiscarded), activity.Username),
            _ => $"{activity}",
         };

         message = message.Trim();
         return message[..1].ToUpperInvariant() + message[1..];
      }

      // Its extension. Older versions wrote its name, which somebody else may have chosen.
      private static string _shownFile(IActivity activity) => NameText.Show(activity.FieldValue ?? string.Empty);
   }
}
