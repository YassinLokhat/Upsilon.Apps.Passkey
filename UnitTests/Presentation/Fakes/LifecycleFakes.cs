using Upsilon.Apps.Passkey.GUI.Presentation.Models;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace UnitTests.Presentation.Fakes
{
   /// <summary>A system that hides the app and brings it back on demand.</summary>
   internal sealed class FakeLifecycle : IAppLifecycle
   {
      public event EventHandler? EnteredBackground;

      public event EventHandler? Resumed;

      public event EventHandler? FocusGained;

      public void Background() => EnteredBackground?.Invoke(this, EventArgs.Empty);

      public void Resume() => Resumed?.Invoke(this, EventArgs.Empty);

      public void Focus() => FocusGained?.Invoke(this, EventArgs.Empty);
   }

   internal sealed class InMemorySettingsStore(AppSettings current) : IAppSettingsStore
   {
      public AppSettings Current { get; set; } = current;

      public string ConfigFilePath => "config.json";

      public bool Load() => true;

      public void Save()
      {
      }

      public AppSettings CreateDefault() => new();
   }
}
