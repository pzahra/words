using Microsoft.VisualStudio.TestTools.UnitTesting;
using PatTech.Localization;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// The analyzer cannot reference the runtime, so it ports the runtime's reading of a
    /// <c>words.ini</c>: a key's name, a file's lines and a value's braces. These hold each port
    /// against the runtime's own, so a change to one that the other lacks fails here.
    /// </summary>
    [TestClass]
    public class RuntimeParityTests
    {
        [TestMethod]
        [DataRow("menu.file-open")]
        [DataRow("errors.404")]
        [DataRow("_x")]
        [DataRow("$unit")]
        [DataRow("हिंदी.शब्द")]
        [DataRow("می‌خواهم")]
        [DataRow("café")]
        [DataRow("café")]
        [DataRow("a😀")]
        [DataRow("́a")]
        [DataRow("")]
        [DataRow("a b")]
        [DataRow("lang.c#")]
        [DataRow("x=y")]
        [DataRow(";z")]
        [DataRow("a:b")]
        [DataRow("a]b")]
        [DataRow("{a}")]
        [DataRow(">a")]
        [DataRow(".a")]
        [DataRow("a.")]
        [DataRow("a..b")]
        [DataRow("-a")]
        [DataRow("a.-b")]
        [DataRow("$")]
        [DataRow("$a.b")]
        [DataRow("a.$b")]
        [DataRow("a\n")]
        public void AKeysName_IsOneToBothOrNeither(string name)
            => Assert.AreEqual(WordsParser.IsKeyName(name), WordsIniKeys.IsKeyName(name));

        private const string Corpus = @"; a comment
value=!en
value-it=Italiano
comment-it=Italian
value-it#other=no form on a label

[app]
value=Pool \\server__name ''q''
value-it=first\
  second_
third ; no comment\
[not.a.header]
context=see {>nope}
value-english=read past\
with its continuation
value-sr-latn-rs=Bazen
[.title]
value : spaced out
value#OTHER=Titles
value-it#few=pochi\\
value#one=the plain value is this form
value#lots=no category
unknown=field
[.title.note]
value={>app} and {{0}

[$version]
value=1.2 {>app}
value#other=1.2s
[.child]
value=a constant has none

[bad name]
value=skipped
[.child]
value=with its children

[]
value=read past
[.child]
value=under nothing

[lang.c#]
value=sharp_
still sharp
[lang.c]
value=C
[again]
value=first {>nope}
value-it=prima
value#few=firsts
value=second
value-IT=seconda
value#FEW=seconds
[last]
value=the file ends in the middle of this_";

        [TestMethod]
        [DataRow("\n")]
        [DataRow("\r\n")]
        [DataRow("\r")]
        public void AFile_KeepsTheValuesTheRuntimeKeeps_JoinedAndUnescapedAlike(string lineBreak)
        {
            string ini = Corpus.ReplaceLineEndings(lineBreak);
            var consumer = new WordsParserToWordsProvider();
            new WordsParser(consumer).Load(new StringReader(ini));
            var entries = consumer.Languages.SelectMany(language => language.Value).ToList();

            var keys = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            var forms = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            ImmutableArray<WordsIniValue> values = WordsIniReader.Read(ini, keys, forms);

            //a label's and a constant's words are no value a runtime renders
            var rendered = entries
                .Where(entry => entry.Key != "" && !entry.Key.StartsWith('$'))
                .Select(entry => (Key: entry.Key.Split('#')[0], entry.Value));
            CollectionAssert.AreEquivalent(rendered.ToList(), values.Select(value => (value.Key, Value: value.Text)).ToList());
            CollectionAssert.AreEquivalent(
                entries.Select(entry => entry.Key).Where(entry => entry.Contains('#')).Distinct().ToList(),
                forms.ToList());
            Assert.IsTrue(values.Length > 8);
            //each kept value is a declared key's, and what is no key name declares none
            CollectionAssert.IsSubsetOf(values.Select(value => value.Key).Distinct().ToList(), keys.ToList());
            CollectionAssert.IsSubsetOf(new[] { "app", "app.title", "$version", "lang.c", "again", "last" }, keys.ToList());
            Assert.IsFalse(keys.Contains("") || keys.Contains("bad name") || keys.Contains("bad name.child") || keys.Contains("lang.c#"));
        }

        //a compilation reads keys and forms alone, and a rule the values: the two passes agree
        [TestMethod]
        public void AReadForKeysAlone_FindsTheKeysAndFormsOfAFullRead_AndKeepsNoValue()
        {
            var keys = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            var forms = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            WordsIniReader.Read(Corpus, keys, forms);

            var keysAlone = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            var formsAlone = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            ImmutableArray<WordsIniValue> values = WordsIniReader.Read(Corpus, keysAlone, formsAlone, withValues: false);

            Assert.AreEqual(0, values.Length);
            CollectionAssert.AreEquivalent(keys.ToList(), keysAlone.ToList());
            CollectionAssert.AreEquivalent(forms.ToList(), formsAlone.ToList());
            Assert.IsTrue(WordsIniReader.Read(Corpus, null, null).Length > 8);
        }

        [TestMethod]
        [DataRow("Hi {0}, {>name} has {$unit}{Count#file}")]
        [DataRow("{{0} and {{>app} and } alone {{0#word}")]
        [DataRow("{01} {0 ,-5 :N2} {0,5} {0:} {0: x } {9999999} {10000000} {00000000001}")]
        [DataRow("{ Name } {Name,3: x } {_n} {Größe} {Café} {a\U0001D465} {x²}")]
        [DataRow("{} {0,x} { 0} {0:{>fmt}} {0:N{>digits}} {>} {$} {>a{b} { 0#w} {0#} {0#a b} {-1} {0,}")]
        [DataRow("{0#.n} {007#word} {Count#a.b} {0#a#b} {Count #word} {0 #word}")]
        [DataRow("{>.sub} {>a b} {>a\nb} {$x y} {>word#other} {>} {>{>a}} {>a}}")]
        [DataRow("x { y {>z")]
        [DataRow("{0:{>a} {>b}")]
        [DataRow("{Name:\n{>a}} {0:\n{>b}} {0,\t5} {Name\t,5}")]
        public void AValuesBraces_NameTheKeysTheRuntimeReads(string value)
            => CollectionAssert.AreEqual(Runtime(value), Port(value), value);

        //a brace that opens nothing is followed for 256 characters and no further, in both
        //readers: within the reach it takes the reference it holds with it, and past it the
        //brace stands alone and the reference is read
        [TestMethod]
        public void ABraceThatOpensNothing_IsFollowedAsFarInBothReaders()
        {
            int read = 0, taken = 0;
            for (int length = 230; length <= 280; ++length)
            {
                var value = "{-" + new string('x', length) + "{>inside}} {>after}";
                var runtime = Runtime(value);
                CollectionAssert.AreEqual(runtime, Port(value), $"{length} characters in");
                if (runtime.Count == 2) { ++read; } else { ++taken; }
            }
            Assert.IsTrue(read > 0 && taken > 0, $"the reach falls inside the lengths tried: {taken} taken, {read} read");
        }

        //values strung from the grammar's own tokens and whole pieces, by a fixed seed: most
        //are malformed somewhere, which is where two readers would part, and many name a key
        [TestMethod]
        public void AnyValuesBraces_NameTheKeysTheRuntimeReads()
        {
            string[] tokens = [
                "{", "{", "}", "}", "{{", "{>", "{$", "{0", "{Count", "#", "#", ",", ":", "-", ".", " ", "0", "19", "a", "key", "Z_", "é", "²", "\n", "\r", "\t",
                "{>key}", "{>.sub}", "{$unit}", "{0#word}", "{Count#.n}", "{0}", "{Name,5:x}", "{>word#other}",
            ];
            var random = new Random(20261204);
            int naming = 0;
            for (int n = 0; n < 50_000; ++n)
            {
                var value = string.Concat(Enumerable.Range(0, random.Next(1, 10)).Select(_ => tokens[random.Next(tokens.Length)]));
                var runtime = Runtime(value);
                CollectionAssert.AreEqual(runtime, Port(value), value);
                naming += runtime.Count > 0 ? 1 : 0;
            }
            Assert.IsTrue(naming > 20_000, $"{naming} of the values name a key");
        }

        private static List<string> Runtime(string value)
            => WordsTemplate.Parse(value)
                .Select(piece => piece switch
                {
                    WordsPiece.Reference reference => $"Reference {reference.Key} at {reference.Start}+{reference.Length}",
                    WordsPiece.Constant constant => $"Constant {constant.Key} at {constant.Start}+{constant.Length}",
                    WordsPiece.Selector selector => $"Selector {selector.Key} at {selector.Start}+{selector.Length}",
                    _ => null,
                })
                .Where(named => named is not null)
                .ToList();

        private static List<string> Port(string value)
            => WordsIniTemplate.References(value)
                .Select(reference => $"{reference.Kind} {reference.Key} at {reference.Start}+{reference.Length}")
                .ToList();
    }
}
