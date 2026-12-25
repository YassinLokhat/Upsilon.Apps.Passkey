using System.Security;

namespace Upsilon.Apps.Passkey.Utils.LeakFilter
{
   /// <summary>
   /// Application-level leak-filter preferences (not stored in the vault).
   /// </summary>
   public sealed class LeakFilterConfig(string filterPath)
   {
      /// <summary>
      /// When <see langword="true"/> and the <c>.pkbf</c> exists, use it after HIBP/XON fail.
      /// Disabling never deletes the on-disk filter.
      /// </summary>
      public bool Enabled { get; set; } = true;

      /// <summary>
      /// Absolute path of the <c>.pkbf</c>; defaults to <c>pwned-ntlm.pkbf</c> next to the
      /// executable.
      /// </summary>
      public string FilterPath { get; set; } = filterPath;

      /// <summary>
      /// The number of days between refreshing an existing <c>.pkbf</c> in the background
      /// at startup. Never triggers a first full build (too heavy for automatic use).
      /// </summary>
      public int AutoUpdateFrequency { get; set; } = 7;

      /// <summary>
      /// Target false-positive rate used for the next full build / rebuild.
      /// Incremental updates keep the on-disk filter sizing unchanged.
      /// </summary>
      public double FalsePositiveRate { get; set; } = BloomSizing.DefaultFalsePositiveRate;

      /// <summary>
      /// Opens the configured filter when enabled and present; otherwise returns <see langword="null"/>.
      /// </summary>
      public ILocalLeakFilter? TryOpenConfiguredFilter()
      {
         if (!Enabled)
         {
            return null;
         }

         if (!File.Exists(FilterPath))
         {
            return null;
         }

         try
         {
            return HibpBloomFile.Open(FilterPath);
         }
         catch (Exception ex)
            when (ex is ArgumentException
            or InvalidDataException
            or NotSupportedException
            or IOException
            or SecurityException
            or UnauthorizedAccessException)
         {
            System.Diagnostics.Trace.TraceWarning($"Offline leak filter could not be opened: {ex}");
            return null;
         }
      }

      /// <summary>
      /// Reads the last committed build time from the <c>.pkbf</c> header when the
      /// file is present and valid. Does not require <see cref="Enabled"/>.
      /// </summary>
      public bool TryGetBuiltUtc(out DateTime builtUtc)
         => HibpBloomFile.TryReadBuiltUtc(FilterPath, out builtUtc);

      /// <summary>
      /// Deletes the resolved <c>.pkbf</c> and what an interrupted build left (see
      /// <see cref="HibpBloomBuilder.GetBuildingPath"/>), each with its range sidecar.
      /// Returns <see langword="false"/> when there was neither.
      /// Does not change <see cref="LeakFilterConfig.Enabled"/>.
      /// </summary>
      /// <exception cref="IOException">
      /// A file is in use, by another copy of the application for example.
      /// </exception>
      public bool TryDeleteFilterFile()
      {
         bool interrupted = _tryDeleteWithSidecar(HibpBloomBuilder.GetBuildingPath(FilterPath));
         return _tryDeleteWithSidecar(FilterPath) || interrupted;
      }

      private static bool _tryDeleteWithSidecar(string path)
      {
         // The filter goes first: one that is in use keeps its sidecar, without which
         // it could not be updated any more.
         bool exists = File.Exists(path);
         if (exists)
         {
            File.Delete(path);
         }

         // An orphaned sidecar would be rejected on the next build anyway, but
         // leaving it behind wastes tens of megabytes.
         HibpRangeStateStore.DeleteFor(path);
         return exists;
      }
   }
}
