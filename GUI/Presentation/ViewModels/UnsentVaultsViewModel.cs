using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels
{
   /// <summary>
   /// The vaults whose last changes are only on this device, for the login screen: which folder
   /// lacks them and why, a new try, and another folder for when that one never answers again.
   /// Owned by the <see cref="LoginViewModel"/>. UI thread only.
   /// </summary>
   internal sealed class UnsentVaultsViewModel : ObservableObject, IDisposable
   {
      private readonly FolderVaults _vaults;
      private bool _isListed;
      private bool _disposed;

      /// <summary>
      /// Lists what waits on this device, and tells what the start of the app sent
      /// (<see cref="FolderVaults.StartReport"/>), if nobody did yet.
      /// </summary>
      public UnsentVaultsViewModel(FolderVaults vaults)
      {
         _vaults = vaults ?? throw new ArgumentNullException(nameof(vaults));
         RetryCommand = new AsyncRelayCommand(_retryAsync, () => !IsBusy);
         MoveCommand = new AsyncRelayCommand(_moveAsync, item => !IsBusy && item is UnsentVault);
         DismissNewsCommand = new RelayCommand(() => News = string.Empty);

         // An earlier login may have told the report: the system can replace the login's view.
         _ = vaults.StartReport is { } report ? _followStartAsync(report) : RefreshAsync(send: false);
      }

      /// <summary>Sends them all again.</summary>
      public AsyncRelayCommand RetryCommand { get; }

      /// <summary>Puts one of <see cref="Items"/>, its parameter, in another folder that the user picks.</summary>
      public AsyncRelayCommand MoveCommand { get; }

      public RelayCommand DismissNewsCommand { get; }

      /// <summary>
      /// The user's vaults are now looked up in another folder: the first one they ever picked,
      /// or the one that just received a vault, when they agreed.
      /// </summary>
      public event EventHandler? VaultFolderChanged;

      public IReadOnlyList<UnsentVault> Items
      {
         get;
         private set => SetProperty(ref field, value, [nameof(HasItems)]);
      } = [];

      public bool HasItems => Items.Count != 0;

      /// <summary>What became of the vaults that were sent (a vault put back, a conflict copy), until dismissed.</summary>
      public string News
      {
         get;
         private set => SetProperty(ref field, value, [nameof(HasNews)]);
      } = string.Empty;

      public bool HasNews => News.Length != 0;

      /// <summary>Why the last command did not work; empty when it did.</summary>
      public string Problem
      {
         get;
         private set => SetProperty(ref field, value, [nameof(HasProblem)]);
      } = string.Empty;

      public bool HasProblem => Problem.Length != 0;

      /// <summary>A folder is being written.</summary>
      public bool IsBusy
      {
         get;
         private set
         {
            if (SetProperty(ref field, value))
            {
               RetryCommand.RaiseCanExecuteChanged();
               MoveCommand.RaiseCanExecuteChanged();
            }
         }
      }

      /// <summary>Reads again what waits on this device.</summary>
      /// <param name="send">Tries to send it first (<see cref="FolderVaults.GetUnsentAsync"/>).</param>
      /// <returns><c>false</c> when it could not be read: nothing changed.</returns>
      public async Task<bool> RefreshAsync(bool send)
      {
         try
         {
            UnsentReport report = await _vaults.GetUnsentAsync(send).ConfigureAwait(true);
            _isListed = true;
            Items = report.Left;
            _tell(report.News);
            return true;
         }
         catch (Exception ex) when (_logFailure(ex))
         {
            return false;
         }
      }

      public void Dispose()
      {
         _disposed = true;
         VaultFolderChanged = null;
      }

      private async Task _retryAsync()
      {
         IsBusy = true;
         Problem = string.Empty;
         try
         {
            _ = await RefreshAsync(send: true).ConfigureAwait(true);
         }
         finally
         {
            IsBusy = false;
         }
      }

      private async Task _moveAsync(object? parameter)
      {
         if (parameter is not UnsentVault vault)
         {
            return;
         }

         IsBusy = true;
         try
         {
            bool isFirst = AppServices.DefaultVaultDirectory is null;
            PickedFolder picked = await VaultFolderPrompt.PickOrStartWithAsync(_vaults).ConfigureAwait(true);
            Problem = picked.Problem;
            if (picked.Folder is not { } folder)
            {
               return;
            }

            if (isFirst)
            {
               VaultFolderChanged?.Invoke(this, EventArgs.Empty);
            }

            if (await _sendToAsync(vault, folder).ConfigureAwait(true) is { } folderName
               && folder != AppServices.DefaultVaultDirectory
               && await _isForAllAsync(folderName).ConfigureAwait(true))
            {
               Problem = WriteBackText.Join(Problem, VaultFolderPrompt.Keep(folder));
               VaultFolderChanged?.Invoke(this, EventArgs.Empty);
            }
         }
         finally
         {
            IsBusy = false;
         }
      }

      /// <returns>Name of the folder that has the vault now; <c>null</c> when it did not move.</returns>
      private async Task<string?> _sendToAsync(UnsentVault vault, string folder)
      {
         string? folderName = null;
         try
         {
            MoveReport report = await _vaults.MoveUnsentAsync(vault.Id, folder).ConfigureAwait(true);
            _tell([report.News]);
            folderName = report.NewFolderName;
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
         {
            AppServices.Log.Warn($"A vault could not be moved to another folder: {ErrorText.ForLog(ex)}");
            Problem = WriteBackText.Join(
               Problem,
               Strings.Format(nameof(Strings.Login_WriteBackFailedWithReason), ErrorText.Describe(ex)));
         }

         _ = await RefreshAsync(send: false).ConfigureAwait(true);
         return folderName;
      }

      // A username is looked up in the usual folder only: it would open what that one still has
      // of the vault, without the changes that were just moved.
      private async Task<bool> _isForAllAsync(string folderName)
         => !_disposed
            && AppServices.Dialogs is { } dialogs
            && await dialogs.ConfirmAsync(
               Strings.Format(nameof(Strings.Msg_UseFolderFromNow), folderName),
               Strings.Title_ConfirmationRequired).ConfigureAwait(true) == DialogResult.Yes;

      private void _tell(IEnumerable<string> news) => News = WriteBackText.Join([News, .. news]);

      // Nobody waits for it: a failure is logged here.
      private async Task _followStartAsync(Task<UnsentReport> start)
      {
         UnsentReport report = new([], []);
         try
         {
            report = await start.ConfigureAwait(false);
         }
         catch (Exception ex) when (_logFailure(ex))
         {
            // Consumed below all the same.
         }

         UiThread.Post(() =>
         {
            // A login that is gone leaves it to the next one.
            if (_disposed || !_vaults.TryConsumeStartReport(start))
            {
               return;
            }

            // A vault may have been opened, and sent what was left of it, since.
            Items = _isListed ? Items : report.Left;
            _tell(report.News);
         });
      }

      private static bool _logFailure(Exception exception)
      {
         AppServices.Log.Warn($"The changes left on this device could not be looked for: {ErrorText.ForLog(exception)}");
         return true;
      }
   }
}
