using System.Buffers;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Models
{
   /// <summary>
   /// One entry of a file picker filter: a label and the extensions it accepts.
   /// <see cref="Services.IDialogService"/> takes filters in the Win32 form
   /// (<c>"Label|*.a;*.b|Other|*.c"</c>, as in the <c>Filter_*</c> resources);
   /// a host whose pickers take extensions (WinRT, Android) reads them with
   /// <see cref="Parse"/>.
   /// </summary>
   internal sealed class FileFilter
   {
      private static readonly SearchValues<char> _extensionCharacters
         = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");

      /// <summary>Creates a filter from a copy of <paramref name="extensions"/>.</summary>
      /// <exception cref="ArgumentException">
      /// <paramref name="label"/> is blank, or <paramref name="extensions"/> is
      /// empty or holds something other than a dot followed by ASCII letters or
      /// digits (<c>.pku</c>).
      /// </exception>
      public FileFilter(string label, IReadOnlyList<string> extensions)
      {
         ArgumentException.ThrowIfNullOrWhiteSpace(label);
         ArgumentNullException.ThrowIfNull(extensions);

         IReadOnlyList<string> copy = [.. extensions];
         if (copy.Count == 0 || !copy.All(_isExtension))
         {
            throw new ArgumentException("A file filter needs extensions, each a dot followed by letters or digits.", nameof(extensions));
         }

         Label = label;
         Extensions = copy;
      }

      public string Label { get; }

      /// <summary>Extensions with their leading dot, as the filter writes them (<c>.pku</c>).</summary>
      public IReadOnlyList<string> Extensions { get; }

      /// <summary>
      /// Reads a Win32 filter: label and pattern list pairs separated by
      /// <c>|</c>, patterns separated by <c>;</c>, each pattern <c>*.</c>
      /// followed by ASCII letters or digits.
      /// </summary>
      /// <exception cref="FormatException">
      /// The filter has no pair, an unpaired part, a blank label, or another
      /// pattern: a translation that breaks a filter must fail, not pick nothing.
      /// </exception>
      public static IReadOnlyList<FileFilter> Parse(string filter)
      {
         ArgumentNullException.ThrowIfNull(filter);

         string[] parts = filter.Split('|');
         if (parts.Length % 2 != 0)
         {
            throw new FormatException($"A file filter alternates labels and patterns: '{filter}'.");
         }

         List<FileFilter> filters = [];
         for (int i = 0; i < parts.Length; i += 2)
         {
            string label = parts[i];
            if (string.IsNullOrWhiteSpace(label))
            {
               throw new FormatException($"A file filter label is blank: '{filter}'.");
            }

            filters.Add(new FileFilter(label, [.. parts[i + 1].Split(';').Select(p => _extension(p, filter))]));
         }

         return filters;
      }

      /// <summary>Every extension of <paramref name="filters"/>, once each, compared without case.</summary>
      public static IReadOnlyList<string> AllExtensions(IEnumerable<FileFilter> filters)
      {
         ArgumentNullException.ThrowIfNull(filters);

         return [.. filters.SelectMany(f => f.Extensions).Distinct(StringComparer.OrdinalIgnoreCase)];
      }

      private static string _extension(string pattern, string filter)
      {
         string extension = pattern.StartsWith('*') ? pattern[1..] : string.Empty;
         if (!_isExtension(extension))
         {
            throw new FormatException($"A file filter pattern must be '*.' followed by letters or digits: '{pattern}' in '{filter}'.");
         }

         return extension;
      }

      private static bool _isExtension(string? extension)
         => extension is { Length: > 1 }
            && extension[0] == '.'
            && !extension.AsSpan(1).ContainsAnyExcept(_extensionCharacters);
   }
}
