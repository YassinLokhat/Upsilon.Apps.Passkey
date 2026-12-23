using FluentAssertions;
using Upsilon.Apps.Passkey.GUI.WPF.Adapters;

namespace Upsilon.Apps.Passkey.UnitTests.Windows.Gui
{
   /// <summary>
   /// How <see cref="WpfClipboardPlatform"/> recognizes its own copies. The rest needs the
   /// real clipboard, which these tests leave alone.
   /// </summary>
   [TestClass]
   public sealed class WpfClipboardPlatformTests
   {
      [TestMethod]
      /*
       * Windows gives a text back without what follows its first NUL: the copy must still
       * be recognized, or it would never be cleared.
      */
      public void Digest_StopsAtTheFirstNul()
      {
         WpfClipboardPlatform platform = new();

         byte[] copied = platform.Digest("secret\0rest");

         _ = copied.Should().Equal(platform.Digest("secret"));
         _ = copied.Should().NotEqual(platform.Digest("secret, rest"));
      }
   }
}
