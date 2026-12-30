using System.Buffers;
using System.Globalization;
using System.Text;

namespace Upsilon.Apps.Passkey.GUI.Presentation.Localization
{
   /// <summary>
   /// Shows the name of a file or a folder, or a path, that another program, or somebody else,
   /// may have chosen. What does not show, or turns the text around, shows as its code
   /// (<c>[U+202E]</c>), so that two names that differ only by it look different. Shown text
   /// only: the name itself stays what opens the file.
   /// </summary>
   internal static class NameText
   {
      private const string CODE_START = "[U+";

      // More than any script piles up on a letter. Beyond that, they cover the text around.
      private const int MAX_MARKS = 8;

      /// <summary>
      /// <paramref name="name"/> as it can be shown. Letters of every script stay, right-to-left
      /// ones too; an emoji made of several shows in parts. Two things are not told apart: letters
      /// that look alike, and what right-to-left letters move (the digits and signs next to them,
      /// two names of a path).
      /// </summary>
      public static string Show(string name)
      {
         ArgumentNullException.ThrowIfNull(name);

         StringBuilder text = new(name.Length);
         int index = 0;

         // A mark (an accent) is drawn on the character before it: there is none yet.
         int marksLeft = 0;
         while (index < name.Length)
         {
            // One half of a pair alone is no character: it shows as its code too.
            bool isCharacter = Rune.DecodeFromUtf16(name.AsSpan(index), out Rune rune, out int length) == OperationStatus.Done;
            bool isMark = isCharacter && _isMark(rune);
            if (isCharacter && _isShown(name, index, rune) && (!isMark || marksLeft > 0))
            {
               _ = text.Append(name, index, length);
               marksLeft = isMark ? marksLeft - 1 : MAX_MARKS;
            }
            else
            {
               _ = text.Append(CultureInfo.InvariantCulture, $"{CODE_START}{(isCharacter ? rune.Value : name[index]):X4}]");
               marksLeft = 0;
            }

            index += length;
         }

         return text.ToString();
      }

      private static bool _isMark(Rune rune)
         => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

      private static bool _isShown(string name, int index, Rune rune)
         => !_isHidden(rune) && !_isEdgeSpace(name, index) && !_isCode(name, index);

      // A space shows between two characters only.
      private static bool _isEdgeSpace(string name, int index)
         => name[index] == ' ' && (index == 0 || index == name.Length - 1);

      // A name that writes a code itself must not pass for the character.
      private static bool _isCode(string name, int index)
         => name.AsSpan(index).StartsWith(CODE_START, StringComparison.Ordinal);

      private static bool _isHidden(Rune rune) => Rune.GetUnicodeCategory(rune) switch
      {
         UnicodeCategory.Control
            or UnicodeCategory.Format
            or UnicodeCategory.PrivateUse
            or UnicodeCategory.OtherNotAssigned
            or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator => true,
         UnicodeCategory.SpaceSeparator => rune.Value != ' ',
         _ => _isBlank(rune.Value),
      };

      // Letters, marks and symbols that draw nothing: joiners, Hangul, Khmer and Khitan fillers,
      // variation selectors, the empty Braille cell, blank hieroglyphs, the musical head without
      // a note, the place of an object.
      private static bool _isBlank(int value) => value is
         0x034F
         or 0x115F or 0x1160
         or 0x17B4 or 0x17B5
         or (>= 0x180B and <= 0x180F)
         or 0x2800
         or 0x3164
         or (>= 0xFE00 and <= 0xFE0F)
         or 0xFFA0
         or 0xFFFC
         or 0x13441 or 0x13442
         or 0x16FE4
         or 0x1D159
         or (>= 0xE0100 and <= 0xE01EF);
   }
}
