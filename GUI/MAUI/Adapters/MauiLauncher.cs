using ILauncher = Upsilon.Apps.Passkey.GUI.Presentation.Ports.ILauncher;

namespace Upsilon.Apps.Passkey.GUI.MAUI.Adapters
{
   /// <summary>Opens an address in the system's browser.</summary>
   internal sealed class MauiLauncher : ILauncher
   {
      /// <summary>
      /// Opens <paramref name="uri"/>. MAUI hands Android the text it was made from, not what was
      /// checked: it is given again in its normal form.
      /// </summary>
      /// <exception cref="InvalidOperationException">Nothing on this system opens it.</exception>
      public async Task OpenUriAsync(Uri uri, CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(uri);

         // Android throws by itself. Windows only answers.
         if (!await Launcher.Default.OpenAsync(new Uri(uri.AbsoluteUri)).ConfigureAwait(true))
         {
            throw new InvalidOperationException("Nothing opens this address.");
         }
      }
   }
}
