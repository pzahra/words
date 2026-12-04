using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.LocalizationAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// The rules' costs (SPEC: Faster lookups, tracing and reading). Each test is a size at
    /// which the cost it guards used to take minutes, under a bound a slow machine keeps with
    /// room to spare: they are there to catch a cliff coming back, not to time the code.
    /// </summary>
    [TestClass]
    public class AnalyzerCostTests
    {
        //the keys that start with a prefix stand together in ordinal order, so the first key
        //not before it answers for all of them
        [TestMethod]
        public void ABuiltKeysStart_IsFoundAsAScanFindsIt()
        {
            var random = new Random(20261205);
            string[] parts = { "app", "App", "menu", "menu-", "file", "fil", "é", "a", "ab", "abc", "z", "$unit", "errors", "404", "_x" };
            string Name() => string.Join(".", Enumerable.Range(0, random.Next(1, 4)).Select(_ => parts[random.Next(parts.Length)]));

            var keys = ImmutableHashSet.CreateRange(StringComparer.Ordinal, Enumerable.Range(0, 400).Select(_ => Name()));
            for (var i = 0; i < 4000; i++)
            {
                var name = Name();
                var prefix = name.Substring(0, random.Next(1, name.Length + 1));
                Assert.AreEqual(
                    keys.Any(key => key.StartsWith(prefix, StringComparison.Ordinal)),
                    WordsKeyAnalyzer.AnyKeyStartsWith(keys, prefix),
                    prefix);
            }
        }

        //a scan of every key for every built key: 200,000 keys and 100,000 absent starts would
        //be twenty billion comparisons
        [TestMethod]
        [Timeout(60000)]
        public void ABuiltKeysStart_IsSoughtAmongSortedKeys()
        {
            var keys = ImmutableHashSet.CreateRange(StringComparer.Ordinal, Enumerable.Range(0, 200000).Select(n => "key.n" + n));
            for (var i = 0; i < 100000; i++)
            {
                Assert.IsFalse(WordsKeyAnalyzer.AnyKeyStartsWith(keys, "nope.n" + i));
            }
            Assert.IsTrue(WordsKeyAnalyzer.AnyKeyStartsWith(keys, "key.n1999"));
        }

        //each use of a local rescanned its scope: 2,000 uses of one local in one method took
        //minutes
        [TestMethod]
        [Timeout(120000)]
        public async Task ALocalUsedTwoThousandTimes_IsTracedOnce()
        {
            var source = new StringBuilder(@"
namespace PatTech.Localization
{
    public class LocalizedAttribute : System.Attribute { public bool Origin { get; set; } }
}

public static class Source
{
    [return: PatTech.Localization.Localized(Origin = true)] public static string Text() => string.Concat(""built"", "" up"");
}

public static class Sink
{
    public static void Show([PatTech.Localization.Localized] string text) { }
}

public class C
{
    static void M()
    {
        string text;
");
            for (var i = 0; i < 2000; i++)
            {
                source.Append("        text = Source.Text(); Sink.Show(text);\n");
            }
            source.Append("    }\n}\n");
            await VerifyCS.VerifyAnalyzerAsync(source.ToString());
        }

        //a large file is not read to its end after the build has moved on
        [TestMethod]
        public void AReadOfAFile_StopsWhenItIsCancelled()
        {
            var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.ThrowsExactly<OperationCanceledException>(
                () => WordsIniReader.Read("[app]\nvalue=x\n", null, null, cancellationToken: cancelled.Token));
        }
    }
}
