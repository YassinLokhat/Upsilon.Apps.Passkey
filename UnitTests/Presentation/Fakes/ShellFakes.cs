using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>
   /// Host views that follow the <see cref="VaultSurface"/> contract and log what
   /// happens to them. The vault view behaves as the WPF modal when
   /// <see cref="ShowingVault"/> closes it, otherwise as a MAUI page: ShowVaultAsync
   /// returns at once and the test closes it later. <see cref="ClosesOnRequest"/>
   /// and <see cref="ReportsClosed"/> break the contract.
   /// </summary>
   internal sealed class FakeShellNavigator : IShellNavigator
   {
      public const string VaultShown = "vault shown";
      public const string VaultClosed = "vault closed";
      public const string SessionViewsClosed = "session views closed";
      public const string LoginShown = "login shown";

      private readonly TaskCompletionSource _vaultGone = new(TaskCreationOptions.RunContinuationsAsynchronously);

      public List<string> Log { get; } = [];

      /// <summary>Whether the vault view closes when the vault asks it to.</summary>
      public bool ClosesOnRequest { get; set; } = true;

      /// <summary>Whether the vault view tells the vault that it closed.</summary>
      public bool ReportsClosed { get; set; } = true;

      /// <summary>The vault last shown.</summary>
      public VaultSurface? Vault { get; private set; }

      /// <summary>Runs while the vault view is up, before ShowVaultAsync returns.</summary>
      public Action<VaultSurface>? ShowingVault { get; set; }

      /// <summary>Runs inside <see cref="CloseSessionViews"/>.</summary>
      public Action? ClosingSessionViews { get; set; }

      public Task ShowVaultAsync(VaultSurface vault)
      {
         Log.Add(VaultShown);
         Vault = vault;
         vault.CloseRequested += (_, _) => _ = ClosesOnRequest && _close();
         ShowingVault?.Invoke(vault);
         return _vaultGone.Task;
      }

      public void CloseSessionViews()
      {
         Log.Add(SessionViewsClosed);
         ClosingSessionViews?.Invoke();
      }

      /// <summary>Runs inside <see cref="ShowLogin"/>.</summary>
      public Action? ShowingLogin { get; set; }

      public void ShowLogin()
      {
         Log.Add(LoginShown);
         ShowingLogin?.Invoke();
      }

      /// <summary>The user closes the vault view: its closing event, then the exit prompt when that was refused.</summary>
      public Task CloseVaultByUserAsync() => _close() ? Task.CompletedTask : Vault!.RequestCloseAsync();

      /// <summary>The vault view goes away without asking (the app shuts down).</summary>
      public void DropVault()
      {
         Vault!.OnClosed();
         _ = _vaultGone.TrySetResult();
      }

      private bool _close()
      {
         if (!Vault!.OnClosing())
         {
            return false;
         }

         Log.Add(VaultClosed);
         try
         {
            if (ReportsClosed)
            {
               Vault.OnClosed();
            }
         }
         finally
         {
            _ = _vaultGone.TrySetResult();
         }

         return true;
      }
   }

   /// <summary>Records each theme and accent applied, in order.</summary>
   internal sealed class RecordingThemePlatform : IThemePlatform
   {
      public List<string> Themes { get; } = [];

      public List<string> Accents { get; } = [];

      /// <summary>Whether the last <see cref="Apply"/> asked for a repaint even without a change.</summary>
      public bool LastForceRefresh { get; private set; }

      /// <summary>Runs inside <see cref="Apply"/>, once recorded.</summary>
      public Action? Applying { get; set; }

      public event EventHandler? SystemThemeChanged { add { } remove { } }

      public void Apply(string themePreference, string accent, bool forceRefresh = false)
      {
         Themes.Add(themePreference);
         Accents.Add(accent);
         LastForceRefresh = forceRefresh;
         Applying?.Invoke();
      }
   }
}
