using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Vaults
{
   /// <summary>
   /// Names of the files the app puts in the user's folder. They say what each file is, so
   /// the user can sort out by hand what an interrupted save left: a <c>.pku</c> is always
   /// a complete vault, a <c>.part</c> is a write that did not finish.
   /// </summary>
   internal static partial class FolderNames
   {
      private const string EXTENSION = ".pku";

      // A file system gives a name 255 bytes. The longest suffix added to a vault's name
      // is Core's, on the private file: a dot, 32 digits and ".tmp".
      private const int MAX_NAME_BYTES = 200;

      /// <summary>The name of a vault the app can work with: a plain <c>.pku</c> name, short enough.</summary>
      public static bool IsUsable(string? fileName)
         => fileName is not null
            && fileName.Length > EXTENSION.Length
            && fileName.EndsWith(EXTENSION, StringComparison.OrdinalIgnoreCase)
            && !fileName.Any(static c => c is '/' or '\\' || char.IsControl(c))
            && Encoding.UTF8.GetByteCount(fileName) <= MAX_NAME_BYTES;

      /// <summary>Whether both name the same file: Android's own storage does not tell the case apart.</summary>
      public static bool AreSame(string name, string other)
         => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

      /// <summary>The new content of a vault while it is written: <c>X (new 2026-12-23 14-05-33).part</c>.</summary>
      public static string Part(string fileName, DateTimeOffset now)
         => $"{Path.GetFileNameWithoutExtension(fileName)} (new {_stamp(now)}).part";

      /// <summary>The version being replaced, until the new one has its name: <c>X (previous 2026-12-23 14-05-33).pku</c>.</summary>
      public static string Previous(string fileName, DateTimeOffset now)
         => $"{Path.GetFileNameWithoutExtension(fileName)} (previous {_stamp(now)}){EXTENSION}";

      /// <summary>
      /// A second version of a vault that was changed on both sides:
      /// <c>X (conflict 2026-12-23 14-05-33).pku</c>. It takes the place of the label of an
      /// earlier conflict, and a long name is cut: the copy is a vault to open like another.
      /// </summary>
      public static string Conflict(string fileName, DateTimeOffset now)
      {
         string stem = Path.GetFileNameWithoutExtension(_conflictSuffix().Replace(fileName, EXTENSION));
         string suffix = $" (conflict {_stamp(now)}){EXTENSION}";
         return $"{_cut(stem, MAX_NAME_BYTES - suffix.Length)}{suffix}";
      }

      /// <summary>Whether <paramref name="name"/> is a write of <paramref name="fileName"/> that did not finish.</summary>
      public static bool IsPartOf(string name, string fileName)
      {
         string stem = Path.GetFileNameWithoutExtension(fileName);
         return name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
            && _partSuffix().IsMatch(name.AsSpan(stem.Length));
      }

      /// <summary>
      /// What the user needs to recognize a conflict copy, <c>(conflict 2026-12-23 14-05-33).pku</c>,
      /// or <c>null</c> when <paramref name="fileName"/> is not one. The rest of the name says nothing:
      /// it is usually a hash.
      /// </summary>
      public static string? ConflictLabel(string fileName)
         => _conflictSuffix().Match(fileName) is { Success: true } match ? match.Value.TrimStart() : null;

      private static string _stamp(DateTimeOffset now)
         => now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);

      // Never in the middle of a character.
      private static string _cut(string text, int maxBytes)
      {
         int bytes = 0;
         int length = 0;
         foreach (Rune rune in text.EnumerateRunes())
         {
            bytes += rune.Utf8SequenceLength;
            if (bytes > maxBytes)
            {
               break;
            }

            length += rune.Utf16SequenceLength;
         }

         return text[..length];
      }

      [GeneratedRegex(@" \(conflict [0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}-[0-9]{2}-[0-9]{2}\)\.pku$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
      private static partial Regex _conflictSuffix();

      [GeneratedRegex(@"^ \(new [0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}-[0-9]{2}-[0-9]{2}\)\.part$", RegexOptions.CultureInvariant)]
      private static partial Regex _partSuffix();
   }
}
