using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.WordsKeyAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// PTL004 (SPEC: PTL004: a key's name by convention): a declared key's name is held to a
    /// few conventions, reported in the words file at the header that writes the segment that
    /// breaks one, and only where a project has turned the rule on.
    /// </summary>
    [TestClass]
    public class WordsKeyConventionTests
    {
        private static Task Verify(string ini, params DiagnosticResult[] expected)
            => Verify(new[] { ("helios-words.ini", ini) }, null, expected);

        private static async Task Verify((string Name, string Text)[] files, string editorconfig, params DiagnosticResult[] expected)
        {
            var test = new VerifyCS.Test();
            //the suites' harness keeps PTL004 off, as a project that has not asked for it does
            test.DisabledDiagnostics.Remove(WordsKeyAnalyzer.ConventionDiagnosticId);
            test.TestState.Sources.Add("class C { }");
            foreach (var (name, text) in files)
            {
                test.TestState.AdditionalFiles.Add((name, text));
            }
            if (editorconfig != null)
            {
                test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", editorconfig));
            }
            test.ExpectedDiagnostics.AddRange(expected);
            await test.RunAsync(CancellationToken.None);
        }

        private static DiagnosticResult Uppercase(int location, string key)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.UppercaseKeyDiagnostic).WithLocation(location).WithArguments(key);

        private static DiagnosticResult Misjoined(int location, string key)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.MisjoinedKeyDiagnostic).WithLocation(location).WithArguments(key);

        private static DiagnosticResult Odd(int location, string key)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.OddCharacterKeyDiagnostic).WithLocation(location).WithArguments(key);

        private static DiagnosticResult Near(int location, string key, string other)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.NearDuplicateKeyDiagnostic).WithLocation(location).WithArguments(key, other);

        private static DiagnosticResult Deep(int location, string key, int segments)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.DeepKeyDiagnostic).WithLocation(location).WithArguments(key, segments);

        [TestMethod]
        public async Task EachConvention_IsReportedOnTheNameOfTheHeaderThatBreaksIt()
        {
            await Verify(@"
[{|#0:Main|}]
value=x
[.title]
value=its base is told at the base's own header
[{|#1:file.save_as|}]
value=x
[{|#2:café.titre|}]
value=x
[{|#3:menu.open-|}]
value=x
[{|#4:menu.save--as|}]
value=x
[{|#5:$Unit|}]
value=a constant is judged after its $
[{|#6:noSpellChecker|}]
value=x
[{|#7:Über_uns|}]
value=x

[good.name-here]
value=x
[errors.404]
value=a segment may start with a digit
[greeting]
value=and a key may stand alone
[bad name]
value=no key name declares no key
[$version]
value=x
",
                Uppercase(0, "Main"),
                Misjoined(1, "file.save_as"),
                Odd(2, "café.titre"),
                Misjoined(3, "menu.open-"),
                Misjoined(4, "menu.save--as"),
                Uppercase(5, "$Unit"),
                Uppercase(6, "noSpellChecker"),
                Misjoined(7, "Über_uns"),
                Odd(7, "Über_uns"));
        }

        //a segment is told once in a file, at the first header that writes it, however many do
        [TestMethod]
        public async Task ASegmentManyHeadersWrite_IsReportedAtTheFirstAlone()
        {
            await Verify(@"
[{|#0:Demo.first|}]
value=x
[Demo.second]
value=x
[Demo.third]
value=x
[{|#1:Demo.Fourth|}]
value=a new segment of its own
[{|#2:Shell|}]
value=x
[.open]
value=x
[{|#3:.Close_All|}]
value=one report of each convention at a header
",
                Uppercase(0, "Demo.first"),
                Uppercase(1, "Demo.Fourth"),
                Uppercase(2, "Shell"),
                Uppercase(3, "Shell.Close_All"),
                Misjoined(3, "Shell.Close_All"));
        }

        [TestMethod]
        public async Task ANameDeeperThanFive_IsReportedAtEachHeaderThatRunsPastIt()
        {
            await Verify(@"
[a.b.c.d.e]
value=five is as deep as a name goes
[{|#0:.f|}]
value=x
[{|#1:.f.g|}]
value=x
[{|#2:one.two.three.four.five.six|}]
value=x
",
                Deep(0, "a.b.c.d.e.f", 6),
                Deep(1, "a.b.c.d.e.f.g", 7),
                Deep(2, "one.two.three.four.five.six", 6));
        }

        //one name written two ways: the spelling off the conventions is the one told, by that
        //and not by which convention it broke, and what hangs under it is not told again
        [TestMethod]
        public async Task ANearDuplicate_IsReportedAtTheSpellingThatIsOff_NamingTheOther()
        {
            await Verify(new[]
            {
                ("a-words.ini", @"
[file.save-as]
value=x
[{|#0:file.save_as|}]
value=x
[main]
value=x
[.title]
value=x
[{|#1:Main|}]
value=x
[.title]
value=its parents differ, and it does not
[shared.key]
value=the same name in two files is one name
[{|#2:tool.Zoom_in|}]
value=x
"),
                ("b-words.ini", @"
[shared.key]
value=x
[{|#3:File.print|}]
value=another file's spelling counts
[{|#4:tool.zoom_In|}]
value=neither spelling keeps the conventions, so each names the other
[{|#5:file.save-|}]
value=a folded spelling off the conventions is no exemption
[{|#6:file.save_|}]
value=x
"),
            },
                null,
                Near(0, "file.save_as", "file.save-as"),
                Near(1, "Main", "main"),
                Near(2, "tool.Zoom_in", "tool.zoom_In"),
                Near(3, "File", "file"),
                Near(4, "tool.zoom_In", "tool.Zoom_in"),
                Near(5, "file.save-", "file.save_"),
                Near(6, "file.save_", "file.save-"));
        }

        //a section of an .editorconfig that matches the file says which conventions it keeps;
        //a section matches a file by its full path, as a build hands it over
        [TestMethod]
        public async Task AFilesConventions_AreItsEditorconfigSections()
        {
            await Verify(new[]
            {
                ("/0/app-words.ini", "[{|#0:App.Title|}]\nvalue=x\n"),
                ("/0/framework-words.ini", "[Framework.Title_Bar]\nvalue=a file this project does not own\n"),
                ("/0/fr-words.ini", "[café.titre]\nvalue=x\n[{|#1:Café.autre|}]\nvalue=x\n[{|#2:a.b.c.d.e.f|}]\nvalue=x\n"),
            },
                "root = true\n\n[framework-words.ini]\nwords_key_conventions = none\n\n[fr-words.ini]\nwords_key_conventions = lowercase, depth\n",
                Uppercase(0, "App.Title"),
                Uppercase(1, "Café.autre"),
                Deep(2, "a.b.c.d.e.f", 6));
        }

        private sealed class HandedOver : AdditionalText
        {
            private readonly SourceText text;

            public HandedOver(string path, string text)
            {
                Path = path;
                this.text = SourceText.From(text);
            }

            public override string Path { get; }

            public override SourceText GetText(CancellationToken cancellationToken = default) => text;
        }

        private static async Task<List<string>> Reported(CSharpCompilationOptions options)
        {
            var files = ImmutableArray.Create<AdditionalText>(new HandedOver("a-words.ini", "[Main.Title]\nvalue=x\n"));
            var compilation = CSharpCompilation.Create(
                "Probe",
                new[] { CSharpSyntaxTree.ParseText("class C { }") },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                options);
            var diagnostics = await compilation
                .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new WordsKeyAnalyzer()), new AnalyzerOptions(files))
                .GetAnalyzerDiagnosticsAsync();
            return diagnostics.Select(d => d.Id).ToList();
        }

        //the rule is a project's choice: a compiler told nothing reports nothing
        [TestMethod]
        public async Task TheRule_IsOffUntilAProjectTurnsItOn()
        {
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
            CollectionAssert.AreEqual(new List<string>(), await Reported(options));

            var on = options.WithSpecificDiagnosticOptions(
                ImmutableDictionary<string, ReportDiagnostic>.Empty.Add(WordsKeyAnalyzer.ConventionDiagnosticId, ReportDiagnostic.Warn));
            CollectionAssert.AreEqual(new List<string> { WordsKeyAnalyzer.ConventionDiagnosticId }, await Reported(on));
        }

        //the conventions are what this repo's own files do
        [TestMethod]
        public void TheReposOwnWordsFiles_KeepEveryConvention()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "Words.slnx")))
            {
                root = root.Parent;
            }
            Assert.IsNotNull(root, "the repo's root, by its Words.slnx");

            string[] passedBy = { "bin", "obj", ".git", ".claude", "node_modules", "words-ini" };
            var files = new List<string>();
            var folders = new Stack<string>();
            folders.Push(root.FullName);
            while (folders.Count > 0)
            {
                var folder = folders.Pop();
                foreach (var sub in Directory.GetDirectories(folder))
                {
                    if (!passedBy.Contains(Path.GetFileName(sub)))
                    {
                        folders.Push(sub);
                    }
                }
                files.AddRange(Directory.GetFiles(folder, "*.ini").Where(WordsIniReader.IsWordsFile));
            }
            Assert.IsTrue(files.Count >= 10, $"only {files.Count} words files found under {root.FullName}");

            var keys = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            var forms = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
            var headers = files.ToDictionary(file => file, file =>
            {
                var read = new List<WordsIniHeader>();
                WordsIniReader.Read(File.ReadAllText(file), keys, forms, read);
                return read;
            });
            var siblings = WordsKeyConventions.Siblings(keys);

            var broken = new List<string>();
            foreach (var file in files)
            {
                foreach (var problem in WordsKeyConventions.Problems(headers[file], siblings, WordsKeyConventions.Parse(null)))
                {
                    broken.Add($"{Path.GetRelativePath(root.FullName, file)}: [{problem.Header.Key}] {problem.Convention}");
                }
            }
            Assert.AreEqual(0, broken.Count, string.Join(Environment.NewLine, broken));
            Assert.IsTrue(keys.Count > 400, $"only {keys.Count} keys read");
        }
    }
}
