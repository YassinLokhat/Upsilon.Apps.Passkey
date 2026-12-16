namespace Upsilon.Apps.Passkey.GUI.Presentation.ViewModels.Vault
{
   /// <summary>
   /// Column widths and density of the desktop vault window, for one window
   /// size. Sizes are in device-independent units.
   /// </summary>
   /// <param name="ServicesWidth">Width of the services column.</param>
   /// <param name="AccountsWidth">Width of the accounts column.</param>
   /// <param name="AccountColumnWidth">Width of the account layer, next to the password core.</param>
   /// <param name="Compact">Tighter spacing, when the window is narrower than 1400 or shorter than 800.</param>
   /// <param name="ShowRightChips">Shortcut chips of the right-hand commands (user and app settings), from 1500 wide.</param>
   /// <param name="ShowCoreChips">
   /// Shortcut chips of the generator and activity commands, the filters and the
   /// password core, from 1400 wide.
   /// </param>
   internal readonly record struct VaultLayoutMetrics(
      double ServicesWidth,
      double AccountsWidth,
      double AccountColumnWidth,
      bool Compact,
      bool ShowRightChips,
      bool ShowCoreChips);

   /// <summary>
   /// Layout of the desktop vault window: the columns grow with the window,
   /// within bounds, and the password core never grows wider than 900. Sizes
   /// are in device-independent units. Pure, so that every desktop host lays
   /// the vault out the same way.
   /// </summary>
   internal static class VaultLayoutPolicy
   {
      private const double CORE_MAX_WIDTH = 900;
      private const double FIXED_CHROME = 150;

      /// <summary>Layout for a window of <paramref name="width"/> × <paramref name="height"/>.</summary>
      public static VaultLayoutMetrics Compute(double width, double height)
      {
         double services = Math.Clamp(width * 0.142, 180, 280);
         double accounts = Math.Clamp(width * 0.136, 170, 260);

         // The account column grows with the window; past the point where the
         // password core would exceed CORE_MAX_WIDTH, it takes the extra width so
         // the core never turns into a vast empty panel.
         double accountColumn = Math.Max(
            Math.Clamp(width * 0.236, 300, 460),
            width - services - accounts - FIXED_CHROME - CORE_MAX_WIDTH);

         return new VaultLayoutMetrics(
            services,
            accounts,
            accountColumn,
            Compact: width < 1400 || height < 800,
            ShowRightChips: width >= 1500,
            ShowCoreChips: width >= 1400);
      }
   }
}
