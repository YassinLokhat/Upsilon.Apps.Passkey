using FluentAssertions;
using Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault;

namespace UnitTests.Presentation
{
   [TestClass]
   public sealed class VaultLayoutPolicyTests
   {
      private const double PRECISION = 1e-9;

      [TestMethod]
      public void Compute_NarrowWindow_KeepsTheMinimumWidths()
      {
         VaultLayoutMetrics layout = VaultLayoutPolicy.Compute(800, 600);

         _ = layout.ServicesWidth.Should().Be(180);
         _ = layout.AccountsWidth.Should().Be(170);
         _ = layout.AccountColumnWidth.Should().Be(300);
         _ = layout.Compact.Should().BeTrue();
         _ = layout.ShowCoreChips.Should().BeFalse();
         _ = layout.ShowRightChips.Should().BeFalse();
      }

      [TestMethod]
      public void Compute_MiddleWidth_ScalesTheColumnsWithTheWindow()
      {
         VaultLayoutMetrics layout = VaultLayoutPolicy.Compute(1600, 900);

         _ = layout.ServicesWidth.Should().BeApproximately(1600 * 0.142, PRECISION);
         _ = layout.AccountsWidth.Should().BeApproximately(1600 * 0.136, PRECISION);
         _ = layout.AccountColumnWidth.Should().BeApproximately(1600 * 0.236, PRECISION);
         _ = layout.Compact.Should().BeFalse();
      }

      [TestMethod]
      public void Compute_WideWindow_CapsTheColumns()
      {
         VaultLayoutMetrics layout = VaultLayoutPolicy.Compute(2000, 1000);

         _ = layout.ServicesWidth.Should().Be(280);
         _ = layout.AccountsWidth.Should().Be(260);
         _ = layout.AccountColumnWidth.Should().Be(460);
      }

      [TestMethod]
      public void Compute_VeryWideWindow_GivesTheExtraWidthToTheAccountColumn()
      {
         // 3000 - 280 (services) - 260 (accounts) - 150 (chrome) - 900 (core maximum).
         VaultLayoutMetrics layout = VaultLayoutPolicy.Compute(3000, 1000);

         _ = layout.AccountColumnWidth.Should().BeApproximately(1410, PRECISION);
      }

      [TestMethod]
      [DataRow(1399d, 900d, true)]
      [DataRow(1400d, 900d, false)]
      [DataRow(1400d, 799d, true)]
      [DataRow(1400d, 800d, false)]
      public void Compute_IsCompact_Below1400By800(double width, double height, bool compact)
         => _ = VaultLayoutPolicy.Compute(width, height).Compact.Should().Be(compact);

      [TestMethod]
      [DataRow(1399d, false, false)]
      [DataRow(1400d, true, false)]
      [DataRow(1499d, true, false)]
      [DataRow(1500d, true, true)]
      public void Compute_ShowsTheShortcutChips_FromTheirWidth(double width, bool coreChips, bool rightChips)
      {
         VaultLayoutMetrics layout = VaultLayoutPolicy.Compute(width, 900);

         _ = layout.ShowCoreChips.Should().Be(coreChips);
         _ = layout.ShowRightChips.Should().Be(rightChips);
      }
   }
}
