using System.Security;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>Asks the user for a folder that can hold vaults, on hosts that keep them in one, and names it.</summary>
   internal static class VaultFolderPrompt
   {
      /// <summary>
      /// Lets the user pick a folder, then tries it (<see cref="FolderVaults.CheckFolderAsync"/>).
      /// UI thread only.
      /// </summary>
      public static async Task<PickedFolder> PickAsync(FolderVaults vaults)
      {
         ArgumentNullException.ThrowIfNull(vaults);

         if (AppServices.Dialogs is not { } dialogs)
         {
            return PickedFolder.None;
         }

         try
         {
            string? folder = await dialogs
               .PickBrowseFolderAsync(Strings.Title_BrowseDatabaseDirectory, AppServices.DefaultVaultDirectory ?? string.Empty)
               .ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(folder))
            {
               return PickedFolder.None;
            }

            await vaults.CheckFolderAsync(folder).ConfigureAwait(true);
            return new PickedFolder(folder, string.Empty);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"A folder cannot hold a vault: {ErrorText.ForLog(ex)}");
            return new PickedFolder(null, Strings.Format(nameof(Strings.Msg_FolderRefused), ErrorText.Describe(ex)));
         }
      }

      /// <summary>
      /// The same. The first folder ever picked becomes that of the user's vaults: they were
      /// never asked for one.
      /// </summary>
      public static async Task<PickedFolder> PickOrStartWithAsync(FolderVaults vaults)
      {
         PickedFolder picked = await PickAsync(vaults).ConfigureAwait(true);
         return picked.Folder is { } folder && AppServices.DefaultVaultDirectory is null
            ? picked with { Problem = Keep(folder) }
            : picked;
      }

      /// <summary>The own name of <paramref name="folder"/>, to show it; empty when the folder cannot be read.</summary>
      public static async Task<string> GetNameAsync(FolderVaults vaults, string folder)
      {
         ArgumentNullException.ThrowIfNull(vaults);

         try
         {
            return await vaults.GetFolderLabelAsync(folder).ConfigureAwait(true);
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
         {
            AppServices.Log.Warn($"The name of the vault folder could not be read: {ErrorText.ForLog(ex)}");
            return string.Empty;
         }
      }

      /// <summary>Makes <paramref name="folder"/> the one where vaults are looked up and created.</summary>
      /// <returns>What to tell the user when it cannot be written in the settings: it is then used until the app stops. Else empty.</returns>
      public static string Keep(string folder)
      {
         if (AppServices.Settings is not { } store)
         {
            return string.Empty;
         }

         store.Current.DefaultDatabaseDirectory = folder;
         try
         {
            store.Save();
            return string.Empty;
         }
         catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
         {
            AppServices.Log.Error($"The vault folder could not be saved: {ErrorText.ForLog(ex)}");
            return Strings.Format(nameof(Strings.Msg_FolderNotKept), ErrorText.Describe(ex));
         }
      }
   }

   /// <summary>What the user picked.</summary>
   /// <param name="Folder">Its address; <c>null</c> when they gave up, or when it cannot hold a vault.</param>
   /// <param name="Problem">What to tell the user, localized; empty when there is nothing to say.</param>
   internal readonly record struct PickedFolder(string? Folder, string Problem)
   {
      public static PickedFolder None { get; } = new(null, string.Empty);
   }
}
