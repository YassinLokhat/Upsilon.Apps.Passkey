namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>
   /// A theme choice shown in the User settings combo box.
   /// <paramref name="Code"/> is the persisted value (<c>System</c>, <c>Light</c>
   /// or <c>Dark</c>).
   /// </summary>
   internal sealed record AppThemeOption(string Code, string DisplayName);
}
