using System;
using System.Collections.Generic;

namespace LocalizationAnalyzer
{
    /// <summary>A convention PTL004 holds a declared key's name to. None is a rule of the runtime's.</summary>
    internal enum WordsKeyConvention
    {
        /// <summary>No segment has one of <c>A</c> to <c>Z</c>.</summary>
        Lowercase,
        /// <summary>A segment's words are joined by one <c>-</c> each: no <c>_</c>, and no <c>-</c> that leads, ends or doubles.</summary>
        Hyphens,
        /// <summary>A segment is made of <c>a</c> to <c>z</c>, <c>0</c> to <c>9</c> and <c>-</c>.</summary>
        Plain,
        /// <summary>No two segments under one parent differ only by case, or by <c>-</c> and <c>_</c>.</summary>
        NearDuplicates,
        /// <summary>A name has at most <see cref="WordsKeyConventions.MaxSegments"/> segments.</summary>
        Depth,
    }

    /// <summary>One convention a header's name breaks.</summary>
    internal sealed class WordsKeyProblem
    {
        public WordsIniHeader Header { get; }
        public WordsKeyConvention Convention { get; }
        /// <summary>For a near-duplicate, the name up to the segment written two ways.</summary>
        public string Own { get; }
        /// <summary>The name it differs from only by spelling, for a near-duplicate.</summary>
        public string Other { get; }
        /// <summary>How many segments the name has, for one too deep.</summary>
        public int Segments { get; }

        public WordsKeyProblem(WordsIniHeader header, WordsKeyConvention convention, string own = null, string other = null, int segments = 0)
        {
            Header = header;
            Convention = convention;
            Own = own;
            Other = other;
            Segments = segments;
        }
    }

    /// <summary>
    /// PTL004's reading of a declared key's name. A name is judged segment by segment, at the
    /// header that writes the segment, and a segment once in a file: the first header to write
    /// it is the one that is told.
    /// </summary>
    internal static class WordsKeyConventions
    {
        /// <summary>The depth past which a name probably needs restructuring.</summary>
        public const int MaxSegments = 5;

        /// <summary>
        /// The <c>.editorconfig</c> key that says, in a section that matches a words file, which
        /// conventions the file keeps: a comma-separated list of <c>lowercase</c>,
        /// <c>hyphens</c>, <c>plain</c>, <c>near-duplicates</c> and <c>depth</c>, or <c>none</c>.
        /// </summary>
        public const string OptionName = "words_key_conventions";

        private static readonly WordsKeyConvention[] All =
        {
            WordsKeyConvention.Lowercase,
            WordsKeyConvention.Hyphens,
            WordsKeyConvention.Plain,
            WordsKeyConvention.NearDuplicates,
            WordsKeyConvention.Depth,
        };

        /// <summary>The conventions an option's value names; all of them where there is no option.</summary>
        public static HashSet<WordsKeyConvention> Parse(string option)
        {
            if (option is null)
            {
                return new HashSet<WordsKeyConvention>(All);
            }
            var chosen = new HashSet<WordsKeyConvention>();
            foreach (var word in option.Split(','))
            {
                switch (word.Trim().ToLowerInvariant())
                {
                    case "lowercase":
                        chosen.Add(WordsKeyConvention.Lowercase);
                        break;
                    case "hyphens":
                        chosen.Add(WordsKeyConvention.Hyphens);
                        break;
                    case "plain":
                        chosen.Add(WordsKeyConvention.Plain);
                        break;
                    case "near-duplicates":
                        chosen.Add(WordsKeyConvention.NearDuplicates);
                        break;
                    case "depth":
                        chosen.Add(WordsKeyConvention.Depth);
                        break;
                    case "all":
                        chosen.UnionWith(All);
                        break;
                }
            }
            return chosen;
        }

        /// <summary>A segment as it is compared for a near-duplicate: lowercase, and <c>_</c> read as <c>-</c>.</summary>
        public static string Fold(string segment) => segment.ToLowerInvariant().Replace('_', '-');

        /// <summary>
        /// Every spelling of each segment the keys declare, by its parent and its folded form:
        /// two spellings under one entry are near-duplicates of each other.
        /// </summary>
        public static Dictionary<string, SortedSet<string>> Siblings(IEnumerable<string> keys)
        {
            var siblings = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                var parent = "";
                foreach (var segment in key.Split('.'))
                {
                    var entry = parent + "\n" + Fold(segment);
                    if (!siblings.TryGetValue(entry, out var spellings))
                    {
                        siblings.Add(entry, spellings = new SortedSet<string>(StringComparer.Ordinal));
                    }
                    spellings.Add(segment);
                    parent = parent.Length == 0 ? segment : parent + "." + segment;
                }
            }
            return siblings;
        }

        /// <summary>
        /// What the headers of one file break, in the order written: at most one report of a
        /// convention at a header, and a segment reported for it at the first header that
        /// writes it and at no other.
        /// </summary>
        public static IEnumerable<WordsKeyProblem> Problems(
                IEnumerable<WordsIniHeader> headers,
                Dictionary<string, SortedSet<string>> siblings,
                HashSet<WordsKeyConvention> conventions)
        {
            var told = new HashSet<string>(StringComparer.Ordinal);
            foreach (var header in headers)
            {
                var segments = header.Key.Split('.');
                WordsKeyProblem lowercase = null, hyphens = null, plain = null, near = null;
                var parent = "";
                for (var i = 0; i < segments.Length; i++)
                {
                    var segment = segments[i];
                    var name = parent.Length == 0 ? segment : parent + "." + segment;
                    // a [.child] writes what follows its base, and the base is its own header's
                    if (name.Length > header.Written)
                    {
                        // a constant is judged after its $
                        var text = i == 0 && segment.StartsWith("$", StringComparison.Ordinal) ? segment.Substring(1) : segment;
                        var other = conventions.Contains(WordsKeyConvention.NearDuplicates) ? NearDuplicateOf(segment, parent, siblings) : null;
                        if (other != null)
                        {
                            // one name written two ways: that says more than which way is off
                            if (told.Add("n\n" + name) && near is null)
                            {
                                near = new WordsKeyProblem(header, WordsKeyConvention.NearDuplicates, name, parent.Length == 0 ? other : parent + "." + other);
                            }
                        }
                        else
                        {
                            if (conventions.Contains(WordsKeyConvention.Lowercase) && HasUppercase(text) && told.Add("l\n" + name) && lowercase is null)
                            {
                                lowercase = new WordsKeyProblem(header, WordsKeyConvention.Lowercase);
                            }
                            if (conventions.Contains(WordsKeyConvention.Hyphens) && MisjoinsWords(text) && told.Add("h\n" + name) && hyphens is null)
                            {
                                hyphens = new WordsKeyProblem(header, WordsKeyConvention.Hyphens);
                            }
                        }
                        if (conventions.Contains(WordsKeyConvention.Plain) && HasOtherCharacter(text) && told.Add("p\n" + name) && plain is null)
                        {
                            plain = new WordsKeyProblem(header, WordsKeyConvention.Plain);
                        }
                    }
                    parent = name;
                }

                if (near != null)
                {
                    yield return near;
                }
                if (lowercase != null)
                {
                    yield return lowercase;
                }
                if (hyphens != null)
                {
                    yield return hyphens;
                }
                if (plain != null)
                {
                    yield return plain;
                }
                if (conventions.Contains(WordsKeyConvention.Depth) && segments.Length > MaxSegments)
                {
                    yield return new WordsKeyProblem(header, WordsKeyConvention.Depth, segments: segments.Length);
                }
            }
        }

        /// <summary>
        /// The sibling a segment differs from only by spelling, where the segment is the one
        /// off its folded form: the folded spelling if a key writes it, else the first other.
        /// The spelling that keeps the conventions is not the one reported; a folded spelling
        /// that breaks them, <c>save-</c> beside <c>save_</c>, is off as the other is.
        /// </summary>
        private static string NearDuplicateOf(string segment, string parent, Dictionary<string, SortedSet<string>> siblings)
        {
            var folded = Fold(segment);
            if (segment == folded && !MisjoinsWords(folded)
                    || !siblings.TryGetValue(parent + "\n" + folded, out var spellings)
                    || spellings.Count < 2)
            {
                return null;
            }
            if (folded != segment && spellings.Contains(folded))
            {
                return folded;
            }
            foreach (var spelling in spellings)
            {
                if (spelling != segment)
                {
                    return spelling;
                }
            }
            return null;
        }

        private static bool HasUppercase(string text)
        {
            foreach (var c in text)
            {
                if (c >= 'A' && c <= 'Z')
                {
                    return true;
                }
            }
            return false;
        }

        private static bool MisjoinsWords(string text)
            => text.IndexOf('_') >= 0
                || text.StartsWith("-", StringComparison.Ordinal)
                || text.EndsWith("-", StringComparison.Ordinal)
                || text.IndexOf("--", StringComparison.Ordinal) >= 0;

        // an uppercase letter and a _ have conventions of their own to answer to
        private static bool HasOtherCharacter(string text)
        {
            foreach (var c in text)
            {
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_'))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
