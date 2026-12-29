using Upsilon.Apps.Passkey.GUI.Presentation.Alerts;
using Upsilon.Apps.Passkey.GUI.WPF.Services;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

using AppServices = Upsilon.Apps.Passkey.GUI.WPF.Services.AppServices;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui.Fakes
{
   internal sealed class FakeSessionService : ISessionService
   {
      public IDatabase? Database { get; set; }

      public IUser? User => Database?.User;

      public AlertBroker Alerts { get; } = new(static () => HostSecurityIssue.None);

      public event EventHandler? SessionChanged;

      public event EventHandler<VaultWriteBackEventArgs>? WriteBackCompleted
      {
         add { }
         remove { }
      }

      public string SourceProblem => string.Empty;

      public void TrackVaultSource(IDatabase database, IVaultSource source)
      {
      }

      public Task<bool> FlushWriteBacksAsync(TimeSpan timeout) => Task.FromResult(true);

      public Task<T> RunSourceOperationAsync<T>(Func<Task<T>> operation) => operation();

      public Task<VaultWriteBackResult?> FlushToSourceAsync() => Task.FromResult<VaultWriteBackResult?>(null);

      public void DeleteVault() => Database?.Delete();

      public Task<VaultDeleteResult> DeleteVaultAsync()
      {
         DeleteVault();
         return Task.FromResult(VaultDeleteResult.Deleted);
      }

      public async Task SaveThenRenameAtEndAsync(IDatabase database, VaultRename rename)
      {
         await database.SaveAsync();
         rename.SetOutcome(new VaultRenameOutcome(false, VaultWriteBackResult.Skipped, database.DatabaseFile));
      }

      public void StartSession(IDatabase database)
      {
         ArgumentNullException.ThrowIfNull(database);
         Database = database;
         Alerts.Attach(database);
         SessionChanged?.Invoke(this, EventArgs.Empty);
      }

      public void EndSession(bool closeDatabase = true)
      {
         if (Database is null)
         {
            return;
         }

         Alerts.Detach();

         if (closeDatabase)
         {
            Database.Close();
         }

         Database = null;
         SessionChanged?.Invoke(this, EventArgs.Empty);
      }

      public void ApplySessionLanguage()
      {
      }

      public void ApplySessionAppearance(bool forceRefresh = false)
      {
      }
   }
}
