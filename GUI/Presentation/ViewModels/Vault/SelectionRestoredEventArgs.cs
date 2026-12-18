namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   /// <summary>Arguments of <see cref="UserServicesViewModel.SelectionRestored"/>.</summary>
   internal sealed class SelectionRestoredEventArgs(bool activate) : EventArgs
   {
      /// <summary>
      /// True after a "Go to" from another window: the host also brings the vault
      /// forward, so that the item, or the warning that it was not found, shows over it.
      /// </summary>
      public bool Activate { get; } = activate;
   }
}
