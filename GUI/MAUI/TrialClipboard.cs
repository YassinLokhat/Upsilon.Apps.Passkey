using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// Temporary clipboard of <see cref="TrialPage"/>, in memory: nothing is copied anywhere. The real
   /// ones come with the platform adapters.
   /// </summary>
   internal sealed class TrialClipboard : IClipboardPlatform
   {
      /// <summary>Whether it refuses its clear, as a system does while another program holds it.</summary>
      public bool Refuses { get; set; }

      public object? Write(string text, TimeSpan? clearAfter) => new();

      public bool TryClear(object copy) => !Refuses;

      public Task<int> RemoveFromHistoryAsync(IReadOnlySet<string> texts, CancellationToken cancellationToken)
         => Task.FromResult(0);
   }
}
