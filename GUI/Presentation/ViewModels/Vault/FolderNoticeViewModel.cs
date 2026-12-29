using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   /// <summary>
   /// What the user of an open vault should know about its folder: it lacks the last changes,
   /// it is slow to answer, or a write left a conflict copy there. Owned by the
   /// <see cref="UserServicesViewModel"/>, on hosts that keep the vaults in a folder. UI thread only.
   /// </summary>
   internal sealed class FolderNoticeViewModel : ObservableObject, IDisposable
   {
      /// <summary>How long a save waits for the folder: the view is busy meanwhile.</summary>
      public static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

      private readonly ISessionService _session = AppServices.Session;
      private readonly TimeSpan _patience;

      // What happened stays until it is dismissed, a failure until a later write succeeds.
      private string _news = string.Empty;
      private string _failure = string.Empty;

      // The write that a save no longer waits for.
      private Task? _slowWrite;

      /// <summary>Follows the writes of the session until it is disposed.</summary>
      /// <param name="patience">Defaults to <see cref="Patience"/>.</param>
      public FolderNoticeViewModel(TimeSpan? patience = null)
      {
         _patience = patience ?? Patience;
         RetryCommand = new AsyncRelayCommand(_session.FlushToSourceAsync, () => IsBehind);
         DismissCommand = new RelayCommand(_dismiss, () => _news.Length != 0);
         _session.WriteBackCompleted += _session_WriteBackCompleted;

         // A write of the login can have failed before anyone here listened.
         _failure = _session.SourceProblem;
         _refresh();
      }

      /// <summary>Localized; empty when there is nothing to say.</summary>
      public string Text
      {
         get;
         private set => SetProperty(ref field, value, [nameof(HasText)]);
      } = string.Empty;

      public bool HasText => Text.Length != 0;

      /// <summary>The last changes are on this device, and not in the folder: its last write failed.</summary>
      public bool IsBehind
      {
         get;
         private set => SetProperty(ref field, value);
      }

      /// <summary>Writes the folder again, while it <see cref="IsBehind"/>.</summary>
      public AsyncRelayCommand RetryCommand { get; }

      /// <summary>Hides what happened. A failure stays: the changes are still not in the folder.</summary>
      public RelayCommand DismissCommand { get; }

      /// <summary>
      /// After a save, waits until the folder has it or refused it. Not for long: the notice then
      /// tells that the folder is slow, until it answers.
      /// </summary>
      public async Task WaitForFolderAsync()
      {
         if (await _session.FlushWriteBacksAsync(_patience).ConfigureAwait(true))
         {
            return;
         }

         Task write = _session.FlushWriteBacksAsync(Timeout.InfiniteTimeSpan);
         _slowWrite = write.IsCompleted ? null : write;
         _refresh();
         _ = _forgetSlowWriteAsync(write);
      }

      public void Dispose() => _session.WriteBackCompleted -= _session_WriteBackCompleted;

      private void _session_WriteBackCompleted(object? sender, VaultWriteBackEventArgs e)
      {
         // The login tells how a session that is over ended.
         if (e.Stage != VaultWriteBackStage.Open)
         {
            return;
         }

         bool isFailure = e.Result == VaultWriteBackResult.Failed;
         _failure = isFailure ? e.Message : string.Empty;
         _news = isFailure ? _news : WriteBackText.Join(_news, e.Message);
         _refresh();
      }

      // The wait never fails: how the write ended comes with its own event, right before.
      private async Task _forgetSlowWriteAsync(Task write)
      {
         await write.ConfigureAwait(false);
         UiThread.Post(() =>
         {
            if (ReferenceEquals(_slowWrite, write))
            {
               _slowWrite = null;
               _refresh();
            }
         });
      }

      private void _dismiss()
      {
         _news = string.Empty;
         _refresh();
      }

      private void _refresh()
      {
         Text = WriteBackText.Join(_news, _failure, _slowWrite is null ? string.Empty : Strings.Folder_StillWriting);
         IsBehind = _failure.Length != 0;
         RetryCommand.RaiseCanExecuteChanged();
         DismissCommand.RaiseCanExecuteChanged();
      }
   }
}
