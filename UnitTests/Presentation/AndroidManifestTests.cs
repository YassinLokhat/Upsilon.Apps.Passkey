using System.Xml.Linq;
using FluentAssertions;

namespace UnitTests.Presentation
{
   /// <summary>The Android manifest of the MAUI host, read here as a plain file, which the project embeds.</summary>
   [TestClass]
   public sealed class AndroidManifestTests
   {
      private static readonly XName _name = XName.Get("name", "http://schemas.android.com/apk/res/android");

      [TestMethod]
      /*
       * A permission is a promise to the user, and SECURITY.md explains each one: none is added here
       * by accident. One that a package adds is only in the merged manifest.
       */
      public void Case01_Permissions_AreOnlyThose()
      {
         using Stream file = typeof(AndroidManifestTests).Assembly.GetManifestResourceStream("AndroidManifest.xml")!;

         _ = XDocument.Load(file).Root!.Elements()
            .Where(static element => element.Name.LocalName.StartsWith("uses-permission", StringComparison.Ordinal))
            .Select(static element => element.Attribute(_name)!.Value)
            .Should().BeEquivalentTo("android.permission.INTERNET", "android.permission.HIDE_OVERLAY_WINDOWS");
      }
   }
}
