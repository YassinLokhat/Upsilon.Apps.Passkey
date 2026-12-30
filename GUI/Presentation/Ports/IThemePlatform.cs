namespace Upsilon.Apps.Passkey.GUI.Presentation.Ports
{
   /// <summary>
   /// Host theme application (light / dark / follow OS) with its accent color. The host
   /// follows a change of the OS by itself while the preference is <c>System</c>.
   /// </summary>
   internal interface IThemePlatform
   {
      /// <summary>
      /// Paints a theme preference (<c>System</c>, <c>Light</c> or <c>Dark</c>)
      /// with an accent color over it (an <see cref="Models.AccentPreferences"/>
      /// code), together: a theme and an accent that change at once cost one
      /// repaint. Nothing is repainted when neither changed, unless
      /// <paramref name="forceRefresh"/> is set.
      /// </summary>
      void Apply(string themePreference, string accent, bool forceRefresh = false);
   }
}
