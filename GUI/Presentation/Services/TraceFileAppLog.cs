using System.Diagnostics;
using System.Globalization;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Daily log file under <see cref="IAppPaths.LogDirectory"/> built on
   /// <see cref="TraceSource"/> (no external dependency). Never throws: what cannot be
   /// written, on a full disk for one, is lost, and what was being done goes on.
   /// </summary>
   internal sealed class TraceFileAppLog : IAppLog, IDisposable
   {
      private readonly TraceSource _source = new("Passkey", SourceLevels.All);

      /// <summary>Writes to the file of the day; nowhere when its folder cannot be created.</summary>
      public TraceFileAppLog(string logDirectory)
         : this()
      {
         ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);

         try
         {
            _ = Directory.CreateDirectory(logDirectory);
            string file = Path.Join(logDirectory, $"app-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");
            _ = _source.Listeners.Add(new TextWriterTraceListener(file, "PasskeyFile"));
         }
         catch (Exception ex) when (ex is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException)
         {
            // Not the default listener instead: on Android, it writes in the system's log.
         }
      }

      /// <summary>Writes with <paramref name="listener"/>.</summary>
      public TraceFileAppLog(TraceListener listener)
         : this()
      {
         ArgumentNullException.ThrowIfNull(listener);
         _ = _source.Listeners.Add(listener);
      }

      private TraceFileAppLog()
      {
         _source.Listeners.Clear();
         Trace.AutoFlush = true;
      }

      public void Info(string message) => _write(TraceEventType.Information, message);

      public void Warn(string message) => _write(TraceEventType.Warning, message);

      public void Error(string message) => _write(TraceEventType.Error, message);

      public void Dispose() => _try(_source.Close);

      private void _write(TraceEventType type, string message)
      {
         string line = $"[{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}] {message}";
         _try(() => _source.TraceEvent(type, 0, line));
      }

      private static void _try(Action write)
      {
         try
         {
            write();
         }
         catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or ObjectDisposedException
            or NotSupportedException)
         {
            // Nothing else can tell it.
         }
      }
   }

   /// <summary>Discards everything (tests, or before the host wires a log).</summary>
   internal sealed class NullAppLog : IAppLog
   {
      public void Info(string message)
      {
      }

      public void Warn(string message)
      {
      }

      public void Error(string message)
      {
      }
   }
}
