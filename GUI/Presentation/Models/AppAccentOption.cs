namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>
   /// An accent colour choice shown in User settings. <paramref name="Code"/> is the
   /// persisted value (see <see cref="AccentPreferences"/>).
   /// </summary>
   internal sealed record AppAccentOption(string Code, string DisplayName);
}
