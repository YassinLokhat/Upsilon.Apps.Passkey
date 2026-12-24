using FluentAssertions;
using System.Runtime.CompilerServices;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;
using Upsilon.Apps.Passkey.Interfaces.Utils;
using Upsilon.Apps.Passkey.UnitTests.Multiplateform.Fakes;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   /// <summary>A login to a vault that takes no more writes.</summary>
   [TestClass]
   public sealed class LoginUnitTests
   {
      [TestMethod]
      /*
       * A vault at its size limit takes no more writes, and only its user can make
       * room in it: it still opens, and still logs its user in. The unsaved changes
       * are recovered, and stay unsaved until there is room. The activity log says
       * so.
       */
      public void Case05_FullVault_StillLogsItsUserIn()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);

         HookSerializationCenter serializationCenter = new() { Serializing = _refuseForSize };
         IDatabase database = _openDatabase(serializationCenter: serializationCenter);
         database.AutoSaveDetected += (_, e) => e.MergeBehavior = AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile;
         _ = database.Login(passkeys[0]).Should().BeNull();
         _ = database.Login(passkeys[1]).Should().NotBeNull();

         _ = database.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         _ = database.User.HasChanged().Should().BeTrue();
         _ = database.Activities!.Should().ContainSingle(x => x.EventType == ActivityEventType.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = database.Activities!.Should().NotContain(x => x.EventType == ActivityEventType.MergeAndSaveThenRemoveAutoSaveFile);
         _ = database.Invoking(x => x.Save()).Should().Throw<IOException>();

         serializationCenter.Serializing = null;
         database.Save();
         _ = database.User.HasChanged().Should().BeFalse();
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");
         _ = reopened.Activities!.Count(x => x.EventType == ActivityEventType.DatabaseOpened).Should().Be(2);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault at its size limit holds unsaved changes that cannot be read: they
       * are discarded, which makes room, and the trace they leave is written then.
       */
      public void Case06_FullVault_StillDiscardsAnUnreadableAutoSave()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);
         string databaseFile = UnitTestsHelper.ComputeDatabaseFilePath();
         UnitTestsHelper.WriteFileZipEntry(databaseFile, "autosave", "damaged");

         HookSerializationCenter serializationCenter = new() { Serializing = _refuseForSize };
         IDatabase database = _openDatabase(serializationCenter: serializationCenter);
         Database core = (Database)database;
         serializationCenter.Serializing = value =>
         {
            if (core.FileLocker.Exists(core.AutoSaveFileEntry))
            {
               _refuseForSize(value);
            }
         };
         _ = database.Login(passkeys[0]).Should().BeNull();
         _ = database.Login(passkeys[1]).Should().NotBeNull();

         _ = core.FileLocker.Exists(core.AutoSaveFileEntry).Should().BeFalse();
         using ActivityCenter stored = core.FileLocker.Open<ActivityCenter>(core.ActivityFileEntry);
         _ = stored.ActivityList.Should().Equal(core.ActivityCenter.ActivityList);
         database.Close();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = reopened.Activities!.Should().ContainSingle(x => x.EventType == ActivityEventType.AutoSaveDiscarded && x.NeedsReview);

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault at its size limit closes without a failure when nobody is logged
       * in: nothing is lost but the trace of this visit.
       */
      public void Case07_FullVault_ClosesWithoutALogin()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray(2);
         _createVaultWithUnsavedChanges(passkeys);

         IDatabase database = _openDatabase(serializationCenter: new HookSerializationCenter { Serializing = _refuseForSize });
         _ = database.Login(passkeys[1]).Should().BeNull();
         _ = database.Invoking(x => x.Close()).Should().NotThrow();

         IDatabase reopened = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         _ = reopened.User!.Services.Should().ContainSingle(x => x.ServiceName == "Pending");

         reopened.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      // As the vault file does at its size limit: neither the activity log nor the
      // database can be written.
      private static void _refuseForSize(object value)
      {
         if (value is ActivityCenter or User)
         {
            throw new VaultFullException();
         }
      }

      private static void _createVaultWithUnsavedChanges(string[] passkeys, [CallerMemberName] string username = "")
      {
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys, username);
         _ = database.User!.AddService("Pending");
         database.Close();
      }

      private static IDatabase _openDatabase(ICryptographyCenter? cryptographyCenter = null,
         ISerializationCenter? serializationCenter = null,
         [CallerMemberName] string username = "")
         => Database.Open(cryptographyCenter ?? UnitTestsHelper.CryptographyCenter,
            serializationCenter ?? UnitTestsHelper.SerializationCenter,
            UnitTestsHelper.FastPasswordFactory,
            UnitTestsHelper.ClipboardManager,
            UnitTestsHelper.SecretMemoryProtector,
            UnitTestsHelper.ComputeDatabaseFilePath(username),
            username);
   }
}
