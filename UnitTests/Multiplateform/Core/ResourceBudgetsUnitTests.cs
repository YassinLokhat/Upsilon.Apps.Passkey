using FluentAssertions;
using Upsilon.Apps.Passkey.Core.Utils;

namespace Upsilon.Apps.Passkey.UnitTests.Multiplateform.Core
{
   [TestClass]
   public sealed class ResourceBudgetsUnitTests
   {
      [TestMethod]
      public void CopyBounded_UnderLimit_Succeeds()
      {
         byte[] data = new byte[1000];
         using MemoryStream input = new(data);
         using MemoryStream output = new();
         ResourceBudgets.CopyBounded(input, output, limit: 1000);
         output.Length.Should().Be(1000);
      }

      [TestMethod]
      public void CopyBounded_OverLimit_ThrowsInvalidData()
      {
         byte[] data = new byte[100];
         using MemoryStream input = new(data);
         using MemoryStream output = new();
         Action act = () => ResourceBudgets.CopyBounded(input, output, limit: 50);
         act.Should().Throw<InvalidDataException>();
      }

      [TestMethod]
      /*
       * A session can read back whatever the archive limits let it write. A row of
       * the activity log takes more than 512 bytes there: its one-time key,
       * encrypted with RSA-4096, does not compress. Base64 makes an entry 4/3 as
       * long as the archive at most, and its content, Base64 in JSON, 16/9.
      */
      public void ReadLimits_CoverWhatASessionCanWrite()
      {
         _ = ResourceBudgets.MaxSavedArchiveBytes.Should().BeLessThan(ResourceBudgets.MaxArchiveBytes);
         _ = (ResourceBudgets.MaxArchiveBytes / 512).Should().BeLessThanOrEqualTo(ResourceBudgets.MaxActivityEntries);
         _ = (ResourceBudgets.MaxArchiveBytes * 4 / 3).Should().BeLessThanOrEqualTo(ResourceBudgets.MaxEntryStoredBytes);
         _ = (ResourceBudgets.MaxArchiveBytes * 16 / 9).Should().BeLessThanOrEqualTo(ResourceBudgets.MaxEntryDecodedBytes);
      }

      [TestMethod]
      /*
       * A log that would be too long once written again is refused when it is read.
       * One that a session wrote never is: its length is not overestimated, only
       * the names of its fields and the line breaks of Windows can be left out.
      */
      public void ActivityLogLength_IsTheOneASessionWrites()
      {
         string[] rows = ["", "row", "\"\\/+&'<>`\n\t\0\u007F", "\u00E9\u4E2D\uD83D\uDE00\uD83D", new string('+', 5_000)];
         using ActivityCenter log = new()
         {
            PublicKey = new string('+', 3_000),
            Signature = new string('+', 2_000),
            ActivityList = [.. rows, .. rows, .. rows],
         };

         int written = UnitTestsHelper.SerializationCenter.Serialize(log).Length;

         _ = log.GetWrittenLength().Should().BeInRange(written - 150, written);
      }
   }
}
