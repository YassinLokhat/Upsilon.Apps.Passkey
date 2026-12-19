using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;


namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   internal sealed class AccountViewModel : ObservableObject, IDisposable
   {
      public readonly IAccount Account;
      private bool _disposed;

      // The editor showing this account's password (see AttachPasswordInput).
      private ISecretInput? _passwordInput;

      public AccountViewModel(IAccount account)
      {
         Account = account;
         AppServices.Session.Alerts.NotifiedAlertsChanged += _onAlertsChanged;

         AddIdentifierCommand = new AsyncRelayCommand(_addIdentifierAsync);
         MoveIdentifierUpCommand = new RelayCommand(_moveIdentifierUp);
         MoveIdentifierDownCommand = new RelayCommand(_moveIdentifierDown);
         DeleteIdentifierCommand = new RelayCommand(_deleteIdentifier);
         CopyIdentifierCommand = new RelayCommand(_copyIdentifier);
         ShowQrCodeIdentifierCommand = new AsyncRelayCommand(() => ClipboardPolicy.ShowQrCodeAsync(SelectedIdentifier?.Identifier));
         CopyPasswordCommand = new RelayCommand(_copyPassword);
         ShowQrCodePasswordCommand = new AsyncRelayCommand(_showQrCodePasswordAsync);
         ViewActivitiesCommand = new AsyncRelayCommand(() => ShowActivitiesAsync(Account.ItemId));
      }

      public ICommand AddIdentifierCommand { get; }
      public ICommand MoveIdentifierUpCommand { get; }
      public ICommand MoveIdentifierDownCommand { get; }
      public ICommand DeleteIdentifierCommand { get; }
      public ICommand CopyIdentifierCommand { get; }
      public ICommand ShowQrCodeIdentifierCommand { get; }

      /// <summary>
      /// Commits the edit in progress (see <see cref="AttachPasswordInput"/>), then
      /// copies the password, cleared after the vault's clipboard delay. Like
      /// <see cref="CommitPassword"/>, not to be run while the vault saves: the
      /// host disables it then, as the WPF view does with its busy cursor.
      /// </summary>
      public ICommand CopyPasswordCommand { get; }

      /// <summary>
      /// Commits the edit in progress (see <see cref="AttachPasswordInput"/>), then
      /// shows the password as a QR code for the vault's display delay. Not to be
      /// run while the vault saves (see <see cref="CopyPasswordCommand"/>).
      /// </summary>
      public ICommand ShowQrCodePasswordCommand { get; }

      public ICommand ViewActivitiesCommand { get; }

      public IdentifierViewModel? SelectedIdentifier
      {
         get;
         set => SetProperty(ref field, value);
      }

      public string AccountDisplay
      {
         get
         {
            string accountDisplay = $"{Account.Label} {Account.Identifiers.First().Value}";
            return $"{(Account.HasChanged() ? "* " : string.Empty)}{accountDisplay.Trim()}";
         }
      }

      public string AccountId => Strings.Format(nameof(Strings.Msg_AccountId), Account.ItemId);

      /// <summary>Accounts list, first line: the label, or the first identifier when unlabeled.</summary>
      public string DisplayTitle => string.IsNullOrWhiteSpace(Account.Label) ? _firstIdentifier : Account.Label;

      /// <summary>Accounts list, second line (mono): the first identifier under a label.</summary>
      public string DisplaySubtitle => string.IsNullOrWhiteSpace(Account.Label) ? string.Empty : _firstIdentifier;

      private string _firstIdentifier => Account.Identifiers.FirstOrDefault()?.Value ?? string.Empty;

      /// <summary>
      /// Test seam: the quality rules (<see cref="SecretQuality.Evaluate"/>).
      /// </summary>
      internal static Func<string, string?, SecretQualityIssue> EvaluateQuality { get; set; } = SecretQuality.Evaluate;

      // The quality of the current password, worked out only when the account is
      // first shown and when the password itself changes (where the plain text is
      // already in hand). Refreshing the ticks never reads the password again.
      private bool _qualityKnown;
      private bool _hasPassword;
      private SecretQualityIssue _qualityIssues;

      private void _evaluateQuality(string? password)
      {
         _hasPassword = !string.IsNullOrEmpty(password);
         _qualityIssues = _hasPassword
            ? EvaluateQuality(password!, AppServices.Session.User?.Username)
            : SecretQualityIssue.None;
         _qualityKnown = true;
      }

      /// <summary>
      /// Quality ticks under the password: the <see cref="SecretQuality"/> rules plus
      /// the duplicate / leak alerts the broker already holds (the same notified,
      /// mask-respecting source as the Alerts menu). No new Core call; nothing
      /// leaves the process.
      /// </summary>
      public IReadOnlyList<QualityCheck> QualityChecks
      {
         get
         {
            if (!_qualityKnown)
            {
               _evaluateQuality(Account.Password);
            }

            if (!_hasPassword)
            {
               return [];
            }

            SecretQualityIssue issues = _qualityIssues;

            bool reused = AppServices.Session.Alerts
               .GetNotifiedAlerts(AlertKinds.DuplicatedPasswords)
               .OfType<IAccountsAlert>()
               .Any(x => x.Accounts.Contains(Account));

            return
            [
               issues.HasFlag(SecretQualityIssue.TooShort)
                  ? new(Strings.Msg_QualityShort, QualityState.Fail)
                  : new(Strings.Msg_Quality12, QualityState.Pass),
               issues.HasFlag(SecretQualityIssue.LowDiversity)
                  ? new(Strings.Msg_QualityFewKinds, QualityState.Fail)
                  : new(Strings.Msg_QualityKinds, QualityState.Pass),
               issues.HasFlag(SecretQualityIssue.MatchesUsername)
                  ? new(Strings.Msg_QualityIsUsername, QualityState.Fail)
                  : new(Strings.Msg_QualityNotUsername, QualityState.Pass),
               reused
                  ? new(Strings.Msg_QualityReused, QualityState.Fail)
                  : WarnIfDuplicatedPassword
                     ? new(Strings.Msg_QualityUnique, QualityState.Pass)
                     : new(Strings.Msg_QualityReuseOff, QualityState.Off),
               PasswordLeaked
                  ? new(Strings.Msg_QualityLeaked, QualityState.Fail)
                  : WarnPasswordLeak
                     ? new(Strings.Msg_QualityLeakClean, QualityState.Pass)
                     : new(Strings.Msg_QualityLeakOff, QualityState.Off),
            ];
         }
      }

      public FieldVisualState LabelState => FieldVisualStateHelper.FromChanged(Account.HasChanged(nameof(Label)));
      public string Label
      {
         get => Account.Label;
         set
         {
            if (Account.Label != value)
            {
               Account.Label = value;
               _notify(nameof(Label));
            }
         }
      }

      public ObservableCollection<IdentifierViewModel> Identifiers { get; } = [];

      public FieldVisualState PasswordState
         => FieldVisualStateHelper.ForEditedSecret(
            isDirty: Account.HasChanged(nameof(Password)),
            isNotifiedWeak: PasswordWeak,
            isNotifiedLeak: PasswordLeaked);

      /// <summary>
      /// The stored password. Never bind it to typing: each change scans the
      /// alerts again. An editor holds what is typed and commits it through
      /// <see cref="CommitPassword"/>. An empty value is ignored, as Core
      /// ignores it: an account keeps its password.
      /// </summary>
      public string Password
      {
         get => Account.Password;
         set
         {
            if (!string.IsNullOrEmpty(value)
               && Account.Password != value)
            {
               Account.Password = value;
               _evaluateQuality(value);
               _notify(nameof(Password));
               OnPropertyChanged(nameof(QualityChecks));
               AppServices.Session.Database?.RefreshAlerts();
            }
         }
      }

      /// <summary>
      /// Binds the editor that shows this account's password, so that commands
      /// without one at hand (Copy, QR, the vault's Save and shortcuts) commit an
      /// edit in progress first. <see langword="null"/> lets go of it, and so does
      /// <see cref="Dispose"/>. The editor is read on a commit only, never as it is
      /// typed in.
      /// </summary>
      public void AttachPasswordInput(ISecretInput? input)
         => _passwordInput = _disposed ? null : input;

      /// <summary>
      /// Commits what <paramref name="input"/> holds as the password. The editor is
      /// read once, and the password (with the alerts) changes only when the value
      /// differs. The editor is not cleared: it goes on showing the stored
      /// password. An emptied editor commits nothing, since Core keeps the stored
      /// password: the editor is given it back. A disposed view model commits
      /// nothing. Not to be called while the vault saves (see
      /// <see cref="UserServicesViewModel.IsSaving"/>): Core writes it on a worker
      /// thread.
      /// </summary>
      /// <returns>True when the password changed.</returns>
      public bool CommitPassword(ISecretInput input)
      {
         ArgumentNullException.ThrowIfNull(input);

         if (_disposed)
         {
            return false;
         }

         string typed = input.Read();
         if (string.Equals(typed, Account.Password, StringComparison.Ordinal))
         {
            return false;
         }

         if (string.IsNullOrEmpty(typed))
         {
            input.Write(Account.Password);
            return false;
         }

         Password = typed;
         return true;
      }

      /// <summary>Commits the attached editor, if any (see <see cref="AttachPasswordInput"/>).</summary>
      /// <returns>True when the password changed.</returns>
      internal bool CommitPendingPassword()
         => _passwordInput is { } input && CommitPassword(input);

      public PasswordViewModel[] Passwords
      {
         get
         {
            PasswordViewModel[] passwords = [.. Account.Passwords
               .OrderByDescending(x => x.Key)
               .Select(x => new PasswordViewModel(x.Key.ToString(Strings.Activity_DateTimeFormat, System.Globalization.CultureInfo.InvariantCulture), x.Value))];

            if (passwords.Length != 0
               && string.IsNullOrEmpty(passwords.Last().Password))
            {
               passwords = passwords[..(passwords.Length - 1)];
            }

            return passwords;
         }
      }

      public FieldVisualState NotesState => FieldVisualStateHelper.FromChanged(Account.HasChanged(nameof(Notes)));
      public string Notes
      {
         get => Account.Notes;
         set
         {
            if (Account.Notes != value)
            {
               Account.Notes = value;
               _notify(nameof(Notes));
            }
         }
      }

      public int RemindPasswordUpdateDelay
      {
         get => Account.PasswordUpdateReminderDelay;
         set
         {
            // The vault refuses a delay out of its bounds: keep within them, and
            // show the bounded value when it differs from what was typed.
            int bounded = Math.Clamp(value, 0, IAccount.MaxPasswordUpdateReminderDelay);

            if (Account.PasswordUpdateReminderDelay != bounded)
            {
               Account.PasswordUpdateReminderDelay = bounded;

               OnPropertyChanged(nameof(RemindPasswordUpdateDelay));
               OnPropertyChanged(nameof(RemindPasswordUpdate));
               AppServices.Session.Database?.RefreshAlerts();
            }
            else if (bounded != value)
            {
               OnPropertyChanged(nameof(RemindPasswordUpdateDelay));
            }
         }
      }

      public bool RemindPasswordUpdate
      {
         get => RemindPasswordUpdateDelay > 0;
         set
         {
            if (RemindPasswordUpdate != value)
            {
               RemindPasswordUpdateDelay = value ? 2 : 0;
               OnPropertyChanged(nameof(RemindPasswordUpdate));
            }
         }
      }

      public bool WarnPasswordLeak
      {
         get => Account.Options.HasFlag(AccountOption.WarnIfPasswordLeaked);
         set
         {
            if (WarnPasswordLeak != value)
            {
               if (value)
               {
                  Account.Options |= AccountOption.WarnIfPasswordLeaked;
               }
               else
               {
                  Account.Options &= ~AccountOption.WarnIfPasswordLeaked;
               }

               OnPropertyChanged(nameof(WarnPasswordLeak));
               OnPropertyChanged(nameof(QualityChecks));
               AppServices.Session.Database?.RefreshAlerts();
            }
         }
      }

      public bool WarnIfDuplicatedPassword
      {
         get => Account.Options.HasFlag(AccountOption.WarnIfDuplicatedPassword);
         set
         {
            if (WarnIfDuplicatedPassword != value)
            {
               if (value)
               {
                  Account.Options |= AccountOption.WarnIfDuplicatedPassword;
               }
               else
               {
                  Account.Options &= ~AccountOption.WarnIfDuplicatedPassword;
               }

               OnPropertyChanged(nameof(WarnIfDuplicatedPassword));
               OnPropertyChanged(nameof(QualityChecks));
               AppServices.Session.Database?.RefreshAlerts();
            }
         }
      }

      public bool WarnIfWeakPassword
      {
         get => Account.Options.HasFlag(AccountOption.WarnIfWeakPassword);
         set
         {
            if (WarnIfWeakPassword != value)
            {
               if (value)
               {
                  Account.Options |= AccountOption.WarnIfWeakPassword;
               }
               else
               {
                  Account.Options &= ~AccountOption.WarnIfWeakPassword;
               }

               OnPropertyChanged(nameof(WarnIfWeakPassword));
               AppServices.Session.Database?.RefreshAlerts();
            }
         }
      }

      public bool PasswordLeaked
         => Account.Options.HasFlag(AccountOption.WarnIfPasswordLeaked)
               && AppServices.Session.Alerts
                  .GetNotifiedAlerts(AlertKinds.PasswordLeaked)
                  .OfType<IAccountsAlert>()
                  .Any(x => x.Accounts.Contains(Account));

      public bool PasswordWeak
         => Account.Options.HasFlag(AccountOption.WarnIfWeakPassword)
               && AppServices.Session.Alerts
                  .GetNotifiedAlerts(AlertKinds.WeakAccountPassword)
                  .OfType<IAccountsAlert>()
                  .Any(x => x.Accounts.Contains(Account));

      public static IIdentifier[] IdentifierAutoCompleteList => AppServices.Session.User?.Services
         .SelectMany(x => x.Accounts)
         .SelectMany(x => x.Identifiers)
         .Where(x => !string.IsNullOrEmpty(x.Value))
         .OrderBy(x => x.Value)
         .ToArray() ?? [];

      public void Dispose()
      {
         if (_disposed)
         {
            return;
         }

         _disposed = true;
         _passwordInput = null;
         AppServices.Session.Alerts.NotifiedAlertsChanged -= _onAlertsChanged;
      }

      /// <summary>
      /// Re-reads account fields after an external model change (Undo/Redo).
      /// Clears identifier VMs so <c>AccountView</c> rebuilds rows from the model.
      /// </summary>
      public void SyncFromModel()
      {
         foreach (IdentifierViewModel identifier in Identifiers)
         {
            identifier.PropertyChanged -= _identifierViewModel_PropertyChanged;
         }

         Identifiers.Clear();

         // Undo / redo may have changed the password: work the quality out again
         // the next time the ticks are shown.
         _qualityKnown = false;
         OnPropertyChanged(string.Empty);
      }

      public void OnLanguageChanged()
      {
         OnPropertyChanged(nameof(AccountId));

         foreach (IdentifierViewModel identifier in Identifiers)
         {
            identifier.OnLanguageChanged();
         }
      }
      public void OnThemeChanged()
      {
         OnPropertyChanged(nameof(LabelState));
         OnPropertyChanged(nameof(PasswordState));
         OnPropertyChanged(nameof(NotesState));

         foreach (IdentifierViewModel identifier in Identifiers)
         {
            identifier.OnThemeChanged();
         }
      }

      private void _onAlertsChanged(object? sender, EventArgs e)
         => UiThread.Post(() =>
         {
            OnPropertyChanged(nameof(PasswordLeaked));
            OnPropertyChanged(nameof(PasswordState));
            OnPropertyChanged(nameof(QualityChecks));
         });

      private void _notify(string propertyName)
      {
         OnPropertyChanged(propertyName);
         OnPropertyChanged($"{propertyName}State");
         OnPropertyChanged(nameof(AccountDisplay));
         OnPropertyChanged(nameof(DisplayTitle));
         OnPropertyChanged(nameof(DisplaySubtitle));
      }

      private void _identifierViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
      {
         if (e.PropertyName is not (nameof(IdentifierViewModel.Identifier) or nameof(IdentifierViewModel.Type)))
         {
            return;
         }

         Account.Identifiers = [.. Identifiers.Select(x => x.ToIdentifier())];

         foreach (IdentifierViewModel identifier in Identifiers)
         {
            identifier.Refresh();
         }

         _notify(string.Empty);
      }

      /// <summary>Rebuilds <see cref="Identifiers"/> from the model; an empty account gets one blank row.</summary>
      public void LoadIdentifiers()
      {
         foreach (IdentifierViewModel existing in Identifiers)
         {
            existing.PropertyChanged -= _identifierViewModel_PropertyChanged;
         }

         Identifiers.Clear();

         if (!Account.Identifiers.Any())
         {
            _ = AddIdentifier(string.Empty);
            return;
         }

         foreach (IIdentifier identifier in Account.Identifiers)
         {
            IdentifierViewModel identifierViewModel = new(Account, identifier);
            Identifiers.Add(identifierViewModel);
            AddIdentifier(identifierViewModel);
         }
      }

      public void AddIdentifier(IdentifierViewModel identifierViewModel)
      {
         identifierViewModel.PropertyChanged += _identifierViewModel_PropertyChanged;

         _identifierViewModel_PropertyChanged(null, new("Identifier"));
      }

      public IdentifierViewModel AddIdentifier(string identifier)
      {
         IdentifierViewModel identifierViewModel = new(Account, identifier);
         identifierViewModel.PropertyChanged += _identifierViewModel_PropertyChanged;

         Identifiers.Add(identifierViewModel);

         _identifierViewModel_PropertyChanged(null, new("Identifier"));

         return identifierViewModel;
      }

      public bool RemoveIdentifier(IdentifierViewModel identifierViewModel)
      {
         if (Identifiers.Count == 1)
         {
            return false;
         }

         _ = Identifiers.Remove(identifierViewModel);

         _identifierViewModel_PropertyChanged(null, new("Identifier"));

         return true;
      }

      public bool MoveIdentifier(int oldIndex, int newIndex)
      {
         if (oldIndex < 0
            || newIndex < 0
            || newIndex >= Identifiers.Count)
         {
            return false;
         }

         (Identifiers[newIndex], Identifiers[oldIndex]) = (Identifiers[oldIndex], Identifiers[newIndex]);

         _identifierViewModel_PropertyChanged(null, new("Identifier"));

         return true;
      }

      private async Task _addIdentifierAsync()
      {
         IdentifierViewModel added = AddIdentifier(string.Empty);
         SelectedIdentifier = added;
         await EditIdentifierAsync(added).ConfigureAwait(true);
      }

      /// <summary>
      /// Opens the insert-identifier picker for <paramref name="identifier"/> and applies a non-empty pick.
      /// A blank row has no type of its own yet: the picker opens on All. The value
      /// goes first, since a new value re-detects the type of a Username, Email or
      /// PhoneNumber row; a type changed in the picker then wins over that detection.
      /// </summary>
      public static async Task EditIdentifierAsync(IdentifierViewModel identifier)
      {
         ArgumentNullException.ThrowIfNull(identifier);
         if (AppServices.Dialogs is not { } dialogs)
         {
            return;
         }

         Identifier? current = string.IsNullOrWhiteSpace(identifier.Identifier) ? null : identifier.ToIdentifier();
         IdentifierType openedOn = current?.Type ?? IdentifierViewModel.AllIdentifierType;
         IIdentifier? picked = await dialogs
            .ShowAsync(new InsertIdentifierRequest(IdentifierAutoCompleteList, current))
            .ConfigureAwait(true);

         if (!string.IsNullOrEmpty(picked?.Value))
         {
            identifier.Identifier = picked.Value;

            // Left on the type it opened on, the picker keeps the detection.
            if (picked.Type != openedOn)
            {
               identifier.Type = picked.Type;
            }
         }
      }

      /// <summary>Opens the activity log filtered on <paramref name="itemId"/>.</summary>
      internal static async Task ShowActivitiesAsync(string itemId)
      {
         if (AppServices.Dialogs is { } dialogs)
         {
            _ = await dialogs.ShowAsync(new ActivitiesRequest(NeedsReview: false, itemId)).ConfigureAwait(true);
         }
      }

      private void _moveIdentifierUp()
      {
         if (SelectedIdentifier is null)
         {
            return;
         }

         int index = Identifiers.IndexOf(SelectedIdentifier);
         if (MoveIdentifier(index, index - 1))
         {
            SelectedIdentifier = Identifiers[index - 1];
         }
      }

      private void _moveIdentifierDown()
      {
         if (SelectedIdentifier is null)
         {
            return;
         }

         int index = Identifiers.IndexOf(SelectedIdentifier);
         if (MoveIdentifier(index, index + 1))
         {
            SelectedIdentifier = Identifiers[index + 1];
         }
      }

      private void _deleteIdentifier()
      {
         if (SelectedIdentifier is null)
         {
            return;
         }

         int index = Identifiers.IndexOf(SelectedIdentifier);
         if (RemoveIdentifier(SelectedIdentifier))
         {
            SelectedIdentifier = Identifiers.Count == 0
               ? null
               : Identifiers[index < Identifiers.Count ? index : Identifiers.Count - 1];
         }
      }

      private void _copyIdentifier()
      {
         if (SelectedIdentifier is null)
         {
            return;
         }

         AppServices.Clipboard?.SetText(SelectedIdentifier.Identifier, ClipboardPolicy.AutoClearAfter);
      }

      private void _copyPassword()
      {
         // Not once the vault is closed: without its settings, the copy would
         // never be cleared. The delay is read with this check, before the
         // commit: a logout in between (on Core's timer thread) cannot turn it
         // into "never cleared".
         if (_disposed || AppServices.Session.User is not { } user)
         {
            return;
         }

         int autoClearAfter = user.Settings.CleaningClipboardTimeout;
         _ = CommitPendingPassword();

         string password = Password;
         if (!string.IsNullOrEmpty(password))
         {
            AppServices.Clipboard?.SetText(password, autoClearAfter);
         }
      }

      private Task _showQrCodePasswordAsync()
      {
         // Not once the vault is closed: without its settings, the QR code would
         // stay until closed. The delay is read with this check, before the
         // commit (see _copyPassword).
         if (_disposed || AppServices.Session.User is not { } user)
         {
            return Task.CompletedTask;
         }

         int showSecretDelay = user.Settings.ShowPasswordDelay;
         _ = CommitPendingPassword();

         return ClipboardPolicy.ShowQrCodeAsync(Password, showSecretDelay);
      }

      public override string ToString() => $"{(Account.HasChanged() ? "* " : string.Empty)}{Account}";
   }
}
