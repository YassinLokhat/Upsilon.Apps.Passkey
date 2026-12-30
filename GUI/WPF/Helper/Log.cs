using System.Diagnostics;
using System.Globalization;
using System.IO;
using Upsilon.Apps.Passkey.GUI.Presentation.Localization;
using Upsilon.Apps.Passkey.GUI.Presentation.Services;

namespace Upsilon.Apps.Passkey.GUI.WPF.Helper
{
   /// <summary>
   /// Application-wide logger built on top of <see cref="TraceSource"/>.
   /// No external dependency is used; entries are written to a rolling daily
   /// file located under <c>%LocalAppData%\Passkey\logs</c>.
   /// </summary>
   internal static class Log
   {
      private static readonly TraceSource _source = new("Passkey", SourceLevels.All);

      static Log()
      {
         _source.Listeners.Clear();

         try
         {
            string directory = DesktopAppPaths.UserLogDirectory;

            _ = Directory.CreateDirectory(directory);

            string file = Path.Join(directory, $"app-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

            TextWriterTraceListener fileListener = new(file, "PasskeyFile");
            _ = _source.Listeners.Add(fileListener);
         }
         catch (Exception ex)
            when (ex is ArgumentException
            or ArgumentNullException
            or PathTooLongException
            or DirectoryNotFoundException
            or IOException
            or UnauthorizedAccessException
            or FileNotFoundException
            or NotSupportedException
            or PlatformNotSupportedException)
         {
            // Logging must never crash the application: silently fall back to
            // an in-memory listener when the file cannot be created.
            _ = _source.Listeners.Add(new DefaultTraceListener());
         }

         Trace.AutoFlush = true;
      }

      public static void Info(string message) => _source.TraceEvent(TraceEventType.Information, 0, _format(message));

      public static void Warn(string message) => _source.TraceEvent(TraceEventType.Warning, 0, _format(message));

      public static void Error(string message) => _source.TraceEvent(TraceEventType.Error, 0, _format(message));

      /// <summary>An error nobody expected: its type, code and stack, never its message, which may hold a path or a name.</summary>
      public static void Error(Exception exception, string message)
         => Error($"{message}: {ErrorText.TraceForLog(exception)}");

      public static void Flush() => _source.Flush();

      private static string _format(string message)
         => $"[{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}] {message}";
   }
}
