using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Upsilon.Apps.Passkey.GUI.Presentation.Ports;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Services
{
   /// <summary>
   /// Daily log file under <see cref="IAppPaths.LogDirectory"/> built on
   /// <see cref="TraceSource"/> (no external dependency). Never throws: what cannot be
   /// written, on a full disk for one, is lost, and what was being done goes on. Nor does it
   /// fill the disk: past <see cref="MaxLength"/>, a file takes nothing more, and it is deleted
   /// at the first start after <see cref="KeptDays"/> days.
   /// </summary>
   internal sealed partial class TraceFileAppLog : IAppLog, IDisposable
   {
      /// <summary>About what a file takes, in characters: thousands of errors with their calls.</summary>
      public const int MaxLength = 5 * 1024 * 1024;

      /// <summary>How many days before today keep their file.</summary>
      public const int KeptDays = 14;

      private readonly TraceSource _source = new("Passkey", SourceLevels.All);
      private long _room = MaxLength;

      /// <summary>Writes to the file of the day; nowhere when its folder cannot be created.</summary>
      public TraceFileAppLog(string logDirectory)
         : this()
      {
         ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);

         try
         {
            _ = Directory.CreateDirectory(logDirectory);
            string file = Path.Join(logDirectory, $"app-{_format(DateTime.Now)}.log");
            _room -= File.Exists(file) ? new FileInfo(file).Length : 0;
            _ = _source.Listeners.Add(new TextWriterTraceListener(file, "PasskeyFile"));
            _deleteOldFiles(logDirectory);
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
         long room = Interlocked.Add(ref _room, -line.Length);
         if (room >= 0)
         {
            _try(() => _source.TraceEvent(type, 0, line));
         }
         else if (room + line.Length >= 0)
         {
            _try(() => _source.TraceEvent(TraceEventType.Warning, 0, "This file is full: nothing more is written in it."));
         }
      }

      // The name says the day: the dates of a file change when it is copied or restored. Any other
      // file stays.
      private static void _deleteOldFiles(string logDirectory)
      {
         string oldestKept = _format(DateTime.Now.AddDays(-KeptDays));
         foreach (string file in Directory.GetFiles(logDirectory)
            .Where(file => _fileName().Match(Path.GetFileName(file)) is { Success: true } name
               && string.CompareOrdinal(name.Groups["day"].Value, oldestKept) < 0))
         {
            _try(() => File.Delete(file));
         }
      }

      private static string _format(DateTime day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

      // .NET puts a GUID before the name when another program writes in the file of the day.
      [GeneratedRegex("^([0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12})?app-(?<day>[0-9]{8})\\.log$", RegexOptions.CultureInvariant)]
      private static partial Regex _fileName();

      private static void _try(Action step)
      {
         try
         {
            step();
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
