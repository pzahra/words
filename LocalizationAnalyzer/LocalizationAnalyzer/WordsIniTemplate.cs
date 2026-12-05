using System;
using System.Collections.Generic;
using System.Globalization;

namespace LocalizationAnalyzer
{
    /// <summary>What a piece of a value names a key as.</summary>
    internal enum WordsIniReferenceKind
    {
        /// <summary><c>{&gt;key}</c>: the key's words in its place.</summary>
        Reference,
        /// <summary><c>{$name}</c>: the constant's value in its place.</summary>
        Constant,
        /// <summary><c>{0#word}</c> or <c>{Count#word}</c>: the form of the key a count picks.</summary>
        Selector,
    }

    /// <summary>A piece of a value that names a key, and its place in the value.</summary>
    internal struct WordsIniReference
    {
        public WordsIniReferenceKind Kind { get; }
        /// <summary>The key as written: <c>.sub</c> is relative to the key whose words hold it, and a constant's has its <c>$</c>.</summary>
        public string Key { get; }
        /// <summary>Where the piece starts in the value, at its brace.</summary>
        public int Start { get; }
        /// <summary>How many of the value's characters it takes, its braces included.</summary>
        public int Length { get; }

        public WordsIniReference(WordsIniReferenceKind kind, string key, int start, int length)
        {
            Kind = kind;
            Key = key;
            Start = start;
            Length = length;
        }
    }

    /// <summary>
    /// Reads a value's braces as the runtime's <c>WordsTemplate.Parse</c> reads them (its spec's
    /// <i>One pass for every brace</i>), ported here since this assembly cannot reference the
    /// runtime: keep them in step. Only the pieces that name a key are kept, but every piece is
    /// read, so an escaped brace (<c>{{</c>) opens nothing, and a brace that opens nothing, as in
    /// <c>{0:{&gt;fmt}}</c>, takes what it holds with it.
    /// </summary>
    internal static class WordsIniTemplate
    {
        // a number or an alignment from here on is none, where string.Format stops
        private const int Limit = 10000000;
        private static readonly char[] Braces = { '{', '}' };

        /// <summary>The references, constants and selectors <paramref name="value"/> holds, in the order written.</summary>
        public static List<WordsIniReference> References(string value)
        {
            var found = new List<WordsIniReference>();
            for (var at = 0; at < value.Length;)
            {
                var brace = value.IndexOf('{', at);
                if (brace < 0)
                {
                    break;
                }
                at = brace;
                if (at + 1 < value.Length && value[at + 1] == '{')
                {
                    at += 2;
                    continue;
                }
                at += Opened(value, at, found);
            }
            return found;
        }

        // the length of the piece the { at `at` opens, noted where it names a key
        private static int Opened(string text, int at, List<WordsIniReference> found)
        {
            var i = at + 1;
            if (i < text.Length && (text[i] == '>' || text[i] == '$'))
            {
                var close = text.IndexOfAny(Braces, i + 1);
                if (close <= i + 1 || text[close] != '}')
                {
                    return Malformed(text, at);
                }
                found.Add(text[i] == '>'
                    ? new WordsIniReference(WordsIniReferenceKind.Reference, text.Substring(i + 1, close - i - 1), at, close + 1 - at)
                    : new WordsIniReference(WordsIniReferenceKind.Constant, text.Substring(i, close - i), at, close + 1 - at));
                return close + 1 - at;
            }

            // a number as string.Format reads it, spaces only after it; a name with any
            // space but a line break around it, as FormatByName reads one
            var numbered = i < text.Length && IsAsciiDigit(text[i]);
            i = Skip(text, i, numbered);
            var argumentStart = i;
            if (numbered)
            {
                while (i < text.Length && IsAsciiDigit(text[i]))
                {
                    ++i;
                }
                if (!int.TryParse(text.Substring(argumentStart, i - argumentStart), NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= Limit)
                {
                    return Malformed(text, at);
                }
            }
            else if (i < text.Length && (IsAsciiLetter(text[i]) || text[i] == '_'))
            {
                while (++i < text.Length && IsWordChar(text[i]))
                {
                }
            }
            else
            {
                return Malformed(text, at);
            }

            // a selector: the argument right inside the brace, a # and a key
            if (i < text.Length && text[i] == '#')
            {
                var keyStart = ++i;
                while (i < text.Length && text[i] != '{' && text[i] != '}' && text[i] != '#' && !char.IsWhiteSpace(text[i]))
                {
                    ++i;
                }
                if (argumentStart != at + 1 || i == keyStart || i == text.Length || text[i] != '}')
                {
                    return Malformed(text, at);
                }
                found.Add(new WordsIniReference(WordsIniReferenceKind.Selector, text.Substring(keyStart, i - keyStart), at, i + 1 - at));
                return i + 1 - at;
            }

            // a format item: an alignment, then a spec, which runs to the } and holds no brace
            i = Skip(text, i, numbered);
            if (i < text.Length && text[i] == ',')
            {
                i = Skip(text, i + 1, numbered);
                if (i < text.Length && text[i] == '-')
                {
                    ++i;
                }
                var digits = i;
                while (i < text.Length && IsAsciiDigit(text[i]))
                {
                    ++i;
                }
                if (i == digits || !int.TryParse(text.Substring(digits, i - digits), NumberStyles.None, CultureInfo.InvariantCulture, out var width) || width >= Limit)
                {
                    return Malformed(text, at);
                }
                i = Skip(text, i, numbered);
            }
            if (i < text.Length && text[i] == ':')
            {
                ++i;
                while (i < text.Length && text[i] != '{' && text[i] != '}' && (numbered || (text[i] != '\r' && text[i] != '\n')))
                {
                    ++i;
                }
            }
            if (i == text.Length || text[i] != '}')
            {
                return Malformed(text, at);
            }
            return i + 1 - at;
        }

        // WordsTemplate.MalformedReach, as written there: how far a brace that opens nothing is
        // followed for the brace that closes it
        internal const int MalformedReach = 256;

        // a brace that opens nothing, through the brace that closes it, or alone if none does
        private static int Malformed(string text, int at)
        {
            var depth = 0;
            var end = Math.Min(text.Length, at + MalformedReach);
            for (var i = at; i < end; ++i)
            {
                if (text[i] == '{')
                {
                    ++depth;
                }
                else if (text[i] == '}' && --depth == 0)
                {
                    return i + 1 - at;
                }
            }
            return 1;
        }

        // past the spaces at i: string.Format's around a number, any but a line break around a name
        private static int Skip(string text, int i, bool numbered)
        {
            while (i < text.Length && (numbered ? text[i] == ' ' : char.IsWhiteSpace(text[i]) && text[i] != '\r' && text[i] != '\n'))
            {
                ++i;
            }
            return i;
        }

        private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

        private static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        // a regular expression's \w: a letter, a digit, a joining mark or a connector
        private static bool IsWordChar(char c)
        {
            switch (CharUnicodeInfo.GetUnicodeCategory(c))
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter:
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.DecimalDigitNumber:
                case UnicodeCategory.ConnectorPunctuation:
                    return true;
                default:
                    return false;
            }
        }
    }
}
