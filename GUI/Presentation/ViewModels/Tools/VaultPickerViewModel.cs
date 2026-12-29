using Upsilon.Apps.Passkey.GUI.Presentation.Helper;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Vaults;
using Upsilon.Apps.Passkey.Interfaces.Utils;

namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Tools
{
   /// <summary>
   /// Picks a vault among those of a folder, conflict copies included, for hosts that keep them
   /// in one. Another folder can be shown, and a vault file from elsewhere copied into it.
   /// The host calls <see cref="LoadAsync"/> once it shows the view. UI thread only.
   /// </summary>
   internal sealed class VaultPickerViewModel : ObservableObject, IDialogViewModel<PickedVault>
   {
      private static readonly string[] _extensions = [".pku"];

      private readonly FolderVaults _vaults;
      private string? _folder;

      // A vault was picked, or the view is gone: nothing more can be picked.
      private bool _isOver;

      /// <summary>Reads nothing yet: <see cref="LoadAsync"/> lists the vaults.</summary>
      /// <param name="folder">The folder to show first; <c>null</c> when the user has none yet.</param>
      public VaultPickerViewModel(FolderVaults vaults, string? folder)
      {
         _vaults = vaults ?? throw new ArgumentNullException(nameof(vaults));
         _folder = folder;
         PickCommand = new RelayCommand(_pick, name => IsIdle && name is string);
         OtherFolderCommand = new AsyncRelayCommand(() => _runAsync(_showOtherFolderAsync), () => IsIdle);
         AddFileCommand = new AsyncRelayCommand(() => _runAsync(_addFileAsync), () => IsIdle && _folder is not null);
      }

      public event EventHandler? CloseRequested;

      public PickedVault? Result { get; private set; }

      /// <summary>Picks the vault whose <see cref="VaultChoice.Name"/> is the parameter, and closes the view.</summary>
      public RelayCommand PickCommand { get; }

      public AsyncRelayCommand OtherFolderCommand { get; }

      public AsyncRelayCommand AddFileCommand { get; }

      /// <summary>Empty until known.</summary>
      public string FolderName
      {
         get;
         private set => SetProperty(ref field, value);
      } = string.Empty;

      /// <summary>Sorted by file name.</summary>
      public IReadOnlyList<VaultChoice> Vaults
      {
         get;
         private set => SetProperty(ref field, value);
      } = [];

      /// <summary>What the list does not say: no vault here, a refused folder or file, a file that was added.</summary>
      public string Message
      {
         get;
         private set => SetProperty(ref field, value, [nameof(HasMessage)]);
      } = string.Empty;

      public bool HasMessage => Message.Length != 0;

      public bool IsBusy
      {
         get;
         private set
         {
            if (SetProperty(ref field, value, [nameof(IsIdle)]))
            {
               PickCommand.RaiseCanExecuteChanged();
               OtherFolderCommand.RaiseCanExecuteChanged();
               AddFileCommand.RaiseCanExecuteChanged();
            }
         }
      }

      public bool IsIdle => !IsBusy;

      /// <summary>Lists the vaults of the folder. A failure is shown, not thrown.</summary>
      public Task LoadAsync() => _runAsync(_listAsync);

      public void OnClosed()
      {
         _isOver = true;
         CloseRequested = null;
      }

      private async Task _runAsync(Func<Task<string>> work)
      {
         IsBusy = true;
         try
         {
            Message = await work().ConfigureAwait(true);
         }
         finally
         {
            IsBusy = false;
         }
      }

      private void _pick(object? parameter)
      {
         if (!_isOver && _folder is { } folder && parameter is string name)
         {
            _isOver = true;
            Result = new PickedVault(_vaults.Locate(folder, name), name);
            CloseRequested?.Invoke(this, EventArgs.Empty);
         }
      }

      private async Task<string> _listAsync()
      {
         if (_folder is not { } folder)
         {
            return Strings.Login_ChooseFolder;
         }

         try
         {
            FolderName = await _vaults.GetFolderLabelAsync(folder).ConfigureAwait(true);
            IReadOnlyList<string> names = await _vaults.ListVaultsAsync(folder).ConfigureAwait(true);
            Vaults = [.. names.Select(static name => new VaultChoice(name))];
            return Vaults.Count == 0 ? Strings.Msg_NoVaultInFolder : string.Empty;
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"The vaults of a folder could not be listed: {ErrorText.ForLog(ex)}");
            Vaults = [];
            return Strings.Format(nameof(Strings.Msg_FolderNotListed), ErrorText.Describe(ex));
         }
      }

      private async Task<string> _showOtherFolderAsync()
      {
         PickedFolder picked = await VaultFolderPrompt.PickOrStartWithAsync(_vaults).ConfigureAwait(true);
         if (picked.Folder is not { } folder)
         {
            // Refused, or nothing picked: the list stays as it was.
            return picked.Problem.Length == 0 ? Message : picked.Problem;
         }

         _folder = folder;
         FolderName = string.Empty;
         return WriteBackText.Join(picked.Problem, await _listAsync().ConfigureAwait(true));
      }

      private async Task<string> _addFileAsync()
      {
         if (_folder is not { } folder || AppServices.Files is not { } files)
         {
            return Message;
         }

         string? name;
         byte[]? vault;
         try
         {
            (name, vault) = await _readPickedFileAsync(files).ConfigureAwait(true);
         }
         catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or NotSupportedException
            or OutOfMemoryException)
         {
            AppServices.Log.Warn($"The vault file to add could not be read: {ErrorText.ForLog(ex)}");
            return Strings.Format(nameof(Strings.Msg_PickedFileFailed), ErrorText.Describe(ex));
         }

         return name is null ? Message : await _addAsync(folder, name, vault).ConfigureAwait(true);
      }

      /// <returns>No name when the user gave up, no content when the file is too long for a vault.</returns>
      private static async Task<(string? Name, byte[]? Vault)> _readPickedFileAsync(IFileExchange files)
      {
         ExchangeFile? file = await files.OpenReadAsync(Strings.Button_AddVaultFile, _extensions).ConfigureAwait(true);
         if (file is null)
         {
            return (null, null);
         }

         await using (file.ConfigureAwait(true))
         {
            return (file.DisplayName, await Task.Run(() => _readAsync(file.Stream)).ConfigureAwait(true));
         }
      }

      private static async Task<byte[]?> _readAsync(Stream stream)
      {
         using MemoryStream content = new();
         byte[] buffer = new byte[81920];
         int read;
         while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) != 0)
         {
            if (content.Length + read > FolderWriter.MaxVaultBytes)
            {
               return null;
            }

            await content.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
         }

         return content.ToArray();
      }

      private async Task<string> _addAsync(string folder, string name, byte[]? vault)
      {
         if (vault is null)
         {
            return Strings.Msg_NotAVault;
         }

         try
         {
            if (!await _vaults.AddAsync(folder, name, vault).ConfigureAwait(true))
            {
               return Strings.Format(nameof(Strings.Msg_VaultTargetExists), NameText.Show(name));
            }
         }
         catch (CorruptedSourceException)
         {
            return Strings.Msg_NotAVault;
         }
         catch (ArgumentException)
         {
            return Strings.Msg_NotAVaultName;
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
         {
            AppServices.Log.Warn($"A vault file could not be added to a folder: {ErrorText.ForLog(ex)}");
            return Strings.Format(nameof(Strings.Msg_FolderRefused), ErrorText.Describe(ex));
         }

         return WriteBackText.Join(Strings.Msg_VaultAdded, await _listAsync().ConfigureAwait(true));
      }
   }

   /// <summary>One vault of the list.</summary>
   /// <param name="Name">Its file name, for <see cref="VaultPickerViewModel.PickCommand"/>.</param>
   internal sealed record VaultChoice(string Name)
   {
      /// <summary>What the list shows.</summary>
      public string Text => NameText.Show(Name);
   }
}
