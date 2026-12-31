using Android.OS;

namespace Upsilon.Apps.Passkey.GUI.MAUI
{
   /// <summary>
   /// The system's clocks, but with a steady one that also counts the time the phone sleeps: the one
   /// of .NET stops then.
   /// </summary>
   internal sealed class AndroidClock : TimeProvider
   {
      public override long TimestampFrequency => 1_000_000_000;

      public override long GetTimestamp() => SystemClock.ElapsedRealtimeNanos();
   }
}
