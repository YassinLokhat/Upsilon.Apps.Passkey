using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Models;
using Upsilon.Apps.Passkey.Core.Utils;
using Upsilon.Apps.Passkey.Interfaces.Enums;
using Upsilon.Apps.Passkey.Interfaces.Models;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class ItemIdUnitTests
   {
      [TestMethod]
      /*
       * Ids used to be hashed from the service name, or from the account label
       * and identifiers: two items made alike shared one, and the Undo of the
       * second add removed both. Each item now gets an id of its own.
      */
      public void Case01_ItemsMadeAlike_GetIdsOfTheirOwn()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IUser user = database.User!;

         IService first = user.AddService("Twin");
         IAccount account = first.AddAccount("Main", UnitTestsHelper.Ids("same@example.com"));
         IAccount twin = first.AddAccount("Main", UnitTestsHelper.Ids("same@example.com"));
         IAccount imported = ((Service)first).AddAccount("Main", UnitTestsHelper.Ids("same@example.com"), string.Empty, []);
         IService second = user.AddService("Twin");

         _ = second.ItemId.Should().NotBe(first.ItemId);
         _ = new[] { first.ItemId, second.ItemId }.Should().AllSatisfy(x => x.Should().StartWith("S"));
         _ = new[] { account.ItemId, twin.ItemId, imported.ItemId }.Should().OnlyHaveUniqueItems()
            .And.AllSatisfy(x => x.Should().StartWith("A"));

         database.EditHistory.Undo();
         _ = user.Services.Select(x => x.ItemId).Should().Equal(first.ItemId);

         database.EditHistory.Undo();
         _ = first.Accounts.Select(x => x.ItemId).Should().Equal(account.ItemId, twin.ItemId);

         database.EditHistory.Undo();
         _ = first.Accounts.Select(x => x.ItemId).Should().Equal(account.ItemId);

         database.Close();
         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A vault written by an earlier version can hold a service, or an account,
       * whose id another one holds, or an account with no usable id. Login gives
       * each later holder an id derived from its own, the first holder keeping
       * it, so a second login without a Save gives the same ids.
      */
      public void Case02_SharedIds_AreSplitAtLogin_TheSameWayEachTime()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService alpha = database.User!.AddService("Alpha");
         IService beta = database.User.AddService("Beta");
         IAccount alphaMain = alpha.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"));
         IAccount betaMain = beta.AddAccount("Main", UnitTestsHelper.Ids("main@example.com"));
         IAccount betaOther = beta.AddAccount("Other", UnitTestsHelper.Ids("other@example.com"));
         string serviceId = alpha.ItemId;
         string accountId = alphaMain.ItemId;
         ((Service)beta).ItemId = serviceId;
         ((Account)betaMain).ItemId = accountId;
         ((Account)betaOther).ItemId = string.Empty;
         database.Save();
         database.Close();

         IDatabase first = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         IService[] services = [.. first.User!.Services];
         IAccount[] accounts = [.. services.SelectMany(x => x.Accounts)];
         string[] ids = _itemIds(first);

         _ = services.Select(x => x.ServiceName).Should().Equal("Alpha", "Beta");
         _ = services[0].ItemId.Should().Be(serviceId);
         _ = services[1].ItemId.Should().NotBe(serviceId).And.StartWith("S");
         _ = accounts.Select(x => x.Label).Should().Equal("Main", "Main", "Other");
         _ = accounts[0].ItemId.Should().Be(accountId);
         _ = accounts[1].ItemId.Should().NotBe(accountId).And.StartWith("A");
         _ = accounts[2].ItemId.Should().StartWith("A").And.HaveLength(accountId.Length);
         _ = ids.Should().OnlyHaveUniqueItems();
         first.Close();

         IDatabase second = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         _ = _itemIds(second).Should().Equal(ids);
         second.Close();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * A change made on an item whose id login split, then left in the
       * autosave, is replayed on that item at the next login.
      */
      public void Case03_ChangeOnASplitItem_IsReplayedOnIt()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService alpha = database.User!.AddService("Alpha");
         IService beta = database.User.AddService("Beta");
         ((Service)beta).ItemId = alpha.ItemId;
         database.Save();
         database.Close();

         IDatabase split = UnitTestsHelper.OpenTestDatabase(passkeys, out _);
         IService splitBeta = split.User!.Services.Single(x => x.ServiceName == "Beta");
         string betaId = splitBeta.ItemId;
         splitBeta.Notes = "beta notes";
         split.Close();

         IDatabase merged = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         IService mergedBeta = merged.User!.Services.Single(x => x.ServiceName == "Beta");
         _ = mergedBeta.ItemId.Should().Be(betaId);
         _ = mergedBeta.Notes.Should().Be("beta notes");
         _ = merged.User.Services.Single(x => x.ServiceName == "Alpha").Notes.Should().BeEmpty();
         merged.Close();

         UnitTestsHelper.ClearTestEnvironment();
      }

      [TestMethod]
      /*
       * An autosave written by an earlier version can add a service whose id
       * another service holds. Replay splits them as soon as that change is
       * applied, so the changes made later on the new service, and kept in the
       * same autosave, find it at the next login.
      */
      public void Case04_ReplayedSharedId_IsSplitBeforeTheNextChange()
      {
         UnitTestsHelper.ClearTestEnvironment();
         string[] passkeys = UnitTestsHelper.GetRandomStringArray();
         IDatabase database = UnitTestsHelper.CreateTestDatabase(passkeys);
         IService alpha = database.User!.AddService("Alpha");
         string alphaId = alpha.ItemId;
         database.Save();

         _ = database.User.AddService("Beta");
         Change added = ((Database)database).AutoSave.Changes.Values
            .SelectMany(static x => x)
            .Single(x => x.ActionType == ActivityEventType.ItemAdded);
         Service recorded = added.NewValue.DeserializeTo<Service>(database.SerializationCenter);
         recorded.ItemId = alphaId;
         added.NewValue = recorded.SerializeWith(database.SerializationCenter);
         _ = added.NewValue.DeserializeTo<Service>(database.SerializationCenter).ItemId.Should().Be(alphaId);

         // A change on Alpha schedules the autosave write that carries the add.
         alpha.Notes = "alpha notes";
         database.Close();

         IDatabase kept = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeWithoutSavingAndKeepAutoSaveFile);
         IService[] services = [.. kept.User!.Services];
         _ = services.Select(x => x.ServiceName).Should().Equal("Alpha", "Beta");
         _ = services[0].ItemId.Should().Be(alphaId);
         _ = services[1].ItemId.Should().NotBe(alphaId).And.StartWith("S");
         string betaId = services[1].ItemId;
         services[1].Notes = "beta notes";
         kept.Close();

         IDatabase merged = UnitTestsHelper.OpenTestDatabase(passkeys, out _, AutoSaveMergeBehavior.MergeAndSaveThenRemoveAutoSaveFile);
         IService mergedAlpha = merged.User!.Services.Single(x => x.ServiceName == "Alpha");
         IService mergedBeta = merged.User.Services.Single(x => x.ServiceName == "Beta");
         _ = mergedAlpha.ItemId.Should().Be(alphaId);
         _ = mergedAlpha.Notes.Should().Be("alpha notes");
         _ = mergedBeta.ItemId.Should().Be(betaId);
         _ = mergedBeta.Notes.Should().Be("beta notes");
         merged.Close();

         UnitTestsHelper.ClearTestEnvironment();
      }

      private static string[] _itemIds(IDatabase database)
         => [.. database.User!.Services.Select(static x => x.ItemId),
            .. database.User.Services.SelectMany(static x => x.Accounts).Select(static x => x.ItemId)];
   }
}
