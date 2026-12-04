using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace LocalizationAnalyzer
{
    /// <summary>
    /// What the <c>*words.ini</c> files of a compilation declare: the keys their headers name, the
    /// plural forms any language writes, and, file by file, the values a runtime renders.
    /// </summary>
    internal sealed class WordsIniSet
    {
        /// <summary>No file, or none that declares a key.</summary>
        public static readonly WordsIniSet Empty = new WordsIniSet(
            ImmutableHashSet<string>.Empty, ImmutableHashSet<string>.Empty, ImmutableArray<WordsIniFile>.Empty);

        /// <summary>Each header whose resolved name is a key name.</summary>
        public ImmutableHashSet<string> Keys { get; }
        /// <summary>Each form some language writes for a key, as the runtime's entry: <c>word#few</c>.</summary>
        public ImmutableHashSet<string> Forms { get; }
        /// <summary>The files, each with the values it holds.</summary>
        public ImmutableArray<WordsIniFile> Files { get; }

        public WordsIniSet(ImmutableHashSet<string> keys, ImmutableHashSet<string> forms, ImmutableArray<WordsIniFile> files)
        {
            Keys = keys;
            Forms = forms;
            Files = files;
        }
    }

    /// <summary>
    /// One <c>*words.ini</c>: the values in it that a runtime renders, in the order written,
    /// and, where PTL004 asks for them, the headers that declare its keys.
    /// </summary>
    internal sealed class WordsIniFile
    {
        public AdditionalText File { get; }
        public ImmutableArray<WordsIniValue> Values { get; }
        public ImmutableArray<WordsIniHeader> Headers { get; }

        public WordsIniFile(AdditionalText file, ImmutableArray<WordsIniValue> values, ImmutableArray<WordsIniHeader> headers)
        {
            File = file;
            Values = values;
            Headers = headers;
        }
    }

    /// <summary>A header that declares a key: the key's full name, and where the file writes the header's own.</summary>
    internal sealed class WordsIniHeader
    {
        /// <summary>The key, as resolved: a <c>[.child]</c>'s base and all.</summary>
        public string Key { get; }
        /// <summary>
        /// How much of <see cref="Key"/> an earlier header wrote: a <c>[.child]</c>'s base, and
        /// nothing of a full header's.
        /// </summary>
        public int Written { get; }
        /// <summary>The name between the brackets, in the file.</summary>
        public TextSpan Name { get; }

        public WordsIniHeader(string key, int written, TextSpan name)
        {
            Key = key;
            Written = written;
            Name = name;
        }
    }

    /// <summary>
    /// A key's words in one language, or one plural form of them, as the runtime holds them:
    /// continuation lines joined and the file's escapes collapsed. Each character remembers where
    /// the file wrote it, so a place in the words is a place in the file.
    /// </summary>
    internal sealed class WordsIniValue
    {
        private readonly int[] offsets;

        /// <summary>The key these are words of: what a relative reference, <c>{&gt;.sub}</c>, resolves against.</summary>
        public string Key { get; }
        /// <summary>The words.</summary>
        public string Text { get; }

        public WordsIniValue(string key, string text, int[] offsets)
        {
            Key = key;
            Text = text;
            this.offsets = offsets;
        }

        /// <summary>Where the file writes the <paramref name="length"/> characters of <see cref="Text"/> from <paramref name="start"/>.</summary>
        public TextSpan SpanOf(int start, int length)
            => TextSpan.FromBounds(offsets[start], offsets[start + length - 1] + 1);
    }

    /// <summary>
    /// Reads <c>*words.ini</c> files as the runtime's <c>WordsParser</c> and its provider read them,
    /// whose grammar is ported here since this assembly cannot reference the runtime: keep them in
    /// step.
    /// </summary>
    internal static class WordsIniReader
    {
        // WordsParser's own patterns, as written there
        private static readonly Regex Block = new Regex(@"^\[(?<1>[^]]*)\]", RegexOptions.ExplicitCapture);
        private static readonly Regex Pair = new Regex(
            @"^(?<key>\w+)(-(?<lang>\w+(?:-\w+)*))?(?<form>#\w+)?\s*[:=]\s*(?<text>.*)",
            RegexOptions.ExplicitCapture);
        private static readonly Regex IsContinuedLine = new Regex(@"^([\\_].|[^\\_])*[\\_]$", RegexOptions.ExplicitCapture);
        private static readonly Regex Comment = new Regex(@"^\s*;", RegexOptions.ExplicitCapture);
        // LanguageCode's: language(-Script)?(-REGION)?
        private static readonly Regex LanguageCode = new Regex(
            @"^[a-zA-Z]{2,3}(-[a-zA-Z]{4})?(-([a-zA-Z]{2}|[0-9]{3}))?\z",
            RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant);

        // words.ini itself, or a name that ends in -words.ini: passwords.ini is no words file
        private static readonly Regex WordsFileName = new Regex(
            @"(^|.+-)words\.ini\z",
            RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly char[] Separators = { '/', '\\' };

        /// <summary>
        /// Whether <paramref name="path"/> names a words file: <c>words.ini</c>, or a name that
        /// ends in <c>-words.ini</c>, case aside.
        /// </summary>
        internal static bool IsWordsFile(string path)
            => path != null && WordsFileName.IsMatch(path.Substring(path.LastIndexOfAny(Separators) + 1));

        /// <summary>Reads every AdditionalFile that <see cref="IsWordsFile"/> names.</summary>
        public static WordsIniSet Load(ImmutableArray<AdditionalText> additionalFiles, CancellationToken cancellationToken, bool withHeaders = false)
        {
            ImmutableHashSet<string>.Builder keys = null;
            ImmutableHashSet<string>.Builder forms = null;
            ImmutableArray<WordsIniFile>.Builder files = null;

            foreach (var file in additionalFiles)
            {
                if (!IsWordsFile(file.Path))
                {
                    continue;
                }
                var text = file.GetText(cancellationToken);
                if (text is null)
                {
                    continue;
                }
                if (keys is null)
                {
                    keys = ImmutableHashSet.CreateBuilder(StringComparer.Ordinal);
                    forms = ImmutableHashSet.CreateBuilder(StringComparer.Ordinal);
                    files = ImmutableArray.CreateBuilder<WordsIniFile>();
                }
                var headers = withHeaders ? new List<WordsIniHeader>() : null;
                var values = Read(text.ToString(), keys, forms, headers);
                files.Add(new WordsIniFile(
                    file,
                    values,
                    headers is null ? ImmutableArray<WordsIniHeader>.Empty : headers.ToImmutableArray()));
            }

            return keys is null ? WordsIniSet.Empty : new WordsIniSet(keys.ToImmutable(), forms.ToImmutable(), files.ToImmutable());
        }

        /// <summary>
        /// Walks the lines as <c>WordsParser.Load</c> does. Each block whose resolved name is a key
        /// name is a key: a <c>[.child]</c> resolves against the last full header, even one that was
        /// no key name, so the children of <c>[a b]</c> and of a constant (<c>[$c]</c>) are no keys
        /// either, and before any full header it resolves against nothing. A key's <c>value</c> and
        /// its forms are kept as the runtime's provider keeps them: none under a block that is no
        /// key, under <c>[]</c> or for a language that is no code, and no form that is no CLDR
        /// category, or <c>#one</c>. A field written again replaces what the file wrote for it
        /// before, as the provider's entry is replaced, so the earlier words are no value.
        /// </summary>
        internal static ImmutableArray<WordsIniValue> Read(
                string text,
                ImmutableHashSet<string>.Builder keys,
                ImmutableHashSet<string>.Builder forms,
                List<WordsIniHeader> headers = null)
        {
            var values = new List<WordsIniValue>();
            // where each field's words stand in values: its key, language and form
            var slots = new Dictionary<string, int>(StringComparer.Ordinal);
            string slot = null;
            var baseKey = "";
            var currentKey = "";
            // whether the block is a key's, so its fields are kept
            var isKey = false;
            // a field's text ended in a continuation: the next line is more of it, whatever it says
            var continued = false;
            // the field being read where a runtime renders it; null for one that is read past
            StringBuilder words = null;
            List<int> offsets = null;

            for (int start = 0, next; start < text.Length; start = next)
            {
                var end = text.IndexOfAny(LineBreaks, start);
                if (end < 0)
                {
                    end = next = text.Length;
                }
                else
                {
                    next = text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
                }
                var line = text.Substring(start, end - start);

                if (continued)
                {
                    continued = Append(words, offsets, line, start);
                    if (!continued && words != null)
                    {
                        Keep(values, slots, slot, new WordsIniValue(currentKey, words.ToString(), offsets.ToArray()));
                        words = null;
                    }
                    continue;
                }
                if (Comment.IsMatch(line))
                {
                    continue;
                }

                var block = Block.Match(line);
                if (block.Success)
                {
                    var name = block.Groups[1].Value;
                    // [] names no key, and leaves none for a [.child] to resolve against
                    var fromBase = 0;
                    if (name.StartsWith(".", StringComparison.Ordinal))
                    {
                        fromBase = baseKey.Length;
                        currentKey = baseKey + name;
                    }
                    else
                    {
                        currentKey = baseKey = name;
                    }
                    isKey = WordsIniKeys.IsKeyName(currentKey);
                    if (isKey)
                    {
                        keys.Add(currentKey);
                        if (headers != null)
                        {
                            headers.Add(new WordsIniHeader(
                                currentKey,
                                fromBase,
                                new TextSpan(start + block.Groups[1].Index, name.Length)));
                        }
                    }
                    continue;
                }

                // a field, kept or read past alike, runs on through its continuations
                var pair = Pair.Match(line);
                if (!pair.Success)
                {
                    continue;
                }
                var form = pair.Groups["form"].Value.ToLowerInvariant();
                var language = pair.Groups["lang"].Value;
                var rendered = isKey
                    && pair.Groups["key"].Value == "value"
                    && (language.Length == 0 || LanguageCode.IsMatch(language))
                    && (form.Length == 0 || IsForm(form));
                if (rendered && form.Length > 0)
                {
                    forms.Add(currentKey + form);
                }
                // a constant's words are text, never looked into
                if (rendered && !currentKey.StartsWith("$", StringComparison.Ordinal))
                {
                    words = new StringBuilder();
                    offsets = new List<int>();
                    slot = currentKey + "\n" + language.ToLowerInvariant() + form;
                }
                var written = pair.Groups["text"];
                continued = Append(words, offsets, written.Value, start + written.Index);
                if (!continued && words != null)
                {
                    Keep(values, slots, slot, new WordsIniValue(currentKey, words.ToString(), offsets.ToArray()));
                    words = null;
                }
            }
            // a field the file ends in the middle of is a field all the same
            if (words != null)
            {
                Keep(values, slots, slot, new WordsIniValue(currentKey, words.ToString(), offsets.ToArray()));
            }

            var kept = ImmutableArray.CreateBuilder<WordsIniValue>(slots.Count);
            foreach (var value in values)
            {
                if (value != null)
                {
                    kept.Add(value);
                }
            }
            return kept.ToImmutable();
        }

        /// <summary>Adds a field's words, in place of what the file wrote for the same field before.</summary>
        private static void Keep(List<WordsIniValue> values, Dictionary<string, int> slots, string slot, WordsIniValue value)
        {
            if (slots.TryGetValue(slot, out var earlier))
            {
                values[earlier] = null;
            }
            slots[slot] = values.Count;
            values.Add(value);
        }

        private static readonly char[] LineBreaks = { '\r', '\n' };

        // CLDR's categories but one: the plain value is that form, so the runtime refuses #one
        private static bool IsForm(string form)
        {
            switch (form)
            {
                case "#zero":
                case "#two":
                case "#few":
                case "#many":
                case "#other":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Adds a field's line to its words as <c>WordsParser.TryReadLine</c> reads it: a trailing
        /// <c>\</c> or <c>_</c> continues the field, the first keeping a line break, and
        /// <c>\\</c>, <c>__</c> and <c>''</c> are each one of theirs. Whether the field goes on;
        /// with no words to add to, that alone.
        /// </summary>
        private static bool Append(StringBuilder words, List<int> offsets, string raw, int at)
        {
            var continued = IsContinuedLine.IsMatch(raw);
            if (words is null)
            {
                return continued;
            }
            var end = continued ? raw.Length - 1 : raw.Length;
            for (var i = 0; i < end; i++)
            {
                var c = raw[i];
                words.Append(c);
                offsets.Add(at + i);
                if ((c == '\\' || c == '_' || c == '\'') && i + 1 < end && raw[i + 1] == c)
                {
                    i++;
                }
            }
            if (continued && raw[end] == '\\')
            {
                words.Append('\n');
                offsets.Add(at + end);
            }
            return continued;
        }
    }
}
