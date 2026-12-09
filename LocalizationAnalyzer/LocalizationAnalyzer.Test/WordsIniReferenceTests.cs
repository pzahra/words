using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.WordsKeyAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// PTL003 (SPEC: PTL003: keys named inside the files): each reference, constant and
    /// selector a rendered value holds, checked against the declared keys and reported where the
    /// file writes it.
    /// </summary>
    [TestClass]
    public class WordsIniReferenceTests
    {
        private static Task Verify(string ini, params DiagnosticResult[] expected)
            => Verify(new[] { ("helios-words.ini", ini) }, expected);

        private static async Task Verify((string Name, string Text)[] files, params DiagnosticResult[] expected)
        {
            var test = new VerifyCS.Test();
            test.TestState.Sources.Add("class C { }");
            foreach (var (name, text) in files)
            {
                test.TestState.AdditionalFiles.Add((name, text));
            }
            test.ExpectedDiagnostics.AddRange(expected);
            await test.RunAsync(CancellationToken.None);
        }

        private static DiagnosticResult Unknown(int location, string key)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownReferenceDiagnostic).WithLocation(location).WithArguments(key);

        private static DiagnosticResult Self(int location, string key)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.SelfReferenceDiagnostic).WithLocation(location).WithArguments(key);

        private static DiagnosticResult Invalid(int location, string key)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.InvalidReferenceDiagnostic).WithLocation(location).WithArguments(key);

        [TestMethod]
        public async Task WhatNamesADeclaredKey_Passes()
        {
            await Verify(@"
value=!en
value-it=Italiano

[$version]
value=1.2

[app]
value=Pool Manager
[.title]
value={>app} {$version}, {>.note} and {>app.title.note}
value-it={>app} {$version}
[.title.note]
value=a note

[word]
value=word
value#other=words
value-it#many=parole

[files]
value={0} {0#word}, {Count#.n}, {>word#other} and {>word#many}, {>word#one} and {>word#OTHER}
[.n]
value=item
");
        }

        [TestMethod]
        public async Task AnUnknownKey_IsReportedWhereItIsWritten_ByTheNameItResolvesTo()
        {
            await Verify(@"
[word]
value=word
value#other=words

[app]
value=see {|#0:{>nope}|} and {|#1:{>.missing}|}
value-it=vedi {|#2:{>nope.it}|}
value#other={|#3:{$none}|} {|#4:{0#nothing}|} {|#5:{Count#.n}|}
[.sub]
value={|#6:{>word#few}|} {|#7:{>word#lots}|} {|#8:{>nope#other}|} {|#9:{>nope#one}|}

[$ver]
value=1
value#other=1s
[shown]
value={$ver} {|#10:{$ver#other}|} {|#11:{$ver#one}|}
",
                Unknown(0, "nope"),
                Unknown(1, "app.missing"),
                Unknown(2, "nope.it"),
                Unknown(3, "$none"),
                Unknown(4, "nothing"),
                Unknown(5, "app.n"),
                Unknown(6, "word#few"),
                Unknown(7, "word#lots"),
                Unknown(8, "nope#other"),
                Unknown(9, "nope#one"),
                Unknown(10, "$ver#other"), // a constant has no forms, written or not
                Unknown(11, "$ver#one"));
        }

        [TestMethod]
        public async Task AKeyNamedInItsOwnWords_IsReported_AsTheRuntimeCutsIt()
        {
            await Verify(@"
value=!en
value-it=Italiano

[item]
value=item
value#other={|#0:{>item}|}s
value-it#other={|#1:{>item#one}|}i

[self]
value=one of {|#2:{>self#other}|}
value#other=many

[count]
value={0} {|#3:{0#count}|}
value#other={0} counts

[group]
value=group
[.part]
value=part of {>group}, {|#4:{>group.part}|} and {>.more}
[.part.more]
value=more

[$app]
value={$app}
",
                Self(0, "item"),
                Self(1, "item"),
                Self(2, "self"),
                Self(3, "count"),
                Self(4, "group.part"));
        }

        [TestMethod]
        public async Task WhatIsNoKeyName_IsReportedAsNone()
        {
            await Verify(@"
[app]
value={|#0:{>a b}|} {|#1:{$x y}|} {|#2:{>.}|} {|#3:{0#a=b}|} {|#4:{>a b#other}|}
",
                Invalid(0, "a b"),
                Invalid(1, "$x y"),
                Invalid(2, "app."),
                Invalid(3, "a=b"),
                Invalid(4, "a b#other"));
        }

        [TestMethod]
        public async Task WhatARuntimeDoesNotRender_IsNotChecked()
        {
            await Verify(@"
value={>nope}
value-it={>nope}

[app]
value=an escaped {{>nope}, a malformed {0:{>nope}} and {0,x{>nope}}
comment={>nope}
context-it={>nope}
param-0=Int:{>nope}
stale-it={>nope}
value-english={>nope}\
{>nope}
value#one={>nope}
value#lots={>nope}_
{>nope}

[$raw]
value={>nope} {0#nope}

[bad name]
value={>nope}
[.child]
value={>nope}

[]
value={>nope}
[.child]
value={>nope}
");
        }

        [TestMethod]
        public async Task AContinuedValue_IsReadAsTheRuntimeJoinsIt()
        {
            await Verify(@"
[app]
value=first\
 {|#0:{>nope}|} and__{|#1:{>gone}|} it''s {|#2:{>far}|}\
[not.a.header] {|#3:{>lost}|}
[.sub]
value=split {|#4:{>no_
pe}|} and {>ap_
p}
",
                Unknown(0, "nope"),
                Unknown(1, "gone"),
                Unknown(2, "far"),
                Unknown(3, "lost"),
                Unknown(4, "nope"));
        }

        [TestMethod]
        public async Task AKeyAnotherFileDeclares_IsKnown()
        {
            await Verify(new[]
            {
                ("framework-words.ini", "[shared]\nvalue=Shared\nvalue#other=Shareds\n"),
                ("app-words.ini", "[app]\nvalue={>shared} {>shared#other} {0#shared} {|#0:{>unshared}|}\n"),
            },
                Unknown(0, "unshared"));
        }

        //a library whose host's file declares the rest turns the files' rule off, and keeps its code checked
        [TestMethod]
        public async Task TurnedOff_TheFilesGoUnchecked_AndTheCodeDoesNot()
        {
            var test = new VerifyCS.Test();
            test.TestState.Sources.Add(@"
namespace PatTech.Localization
{
    [System.AttributeUsage(System.AttributeTargets.Parameter)]
    public class WordsKeyAttribute : System.Attribute { }
}

class C
{
    static void Use([PatTech.Localization.WordsKey] string key) { }
    static void M()
    {
        Use(""library.title"");
        Use({|#0:""library.titel""|});
    }
}");
            test.TestState.AdditionalFiles.Add(("library-words.ini", "[library.title]\nvalue=For {$framework}\n"));
            test.DisabledDiagnostics.Add(WordsKeyAnalyzer.ReferenceDiagnosticId);
            test.ExpectedDiagnostics.Add(VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyDiagnostic).WithLocation(0).WithArguments("library.titel"));
            await test.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task AFileNamedOtherwise_IsNotRead()
        {
            await Verify(new[]
            {
                ("app-words.ini", "[app]\nvalue=x\n"),
                ("settings.ini", "[app]\nvalue={>nope}\n"),
            });
        }

        //words.ini itself and whatever ends in -words.ini, case aside: a name that only ends in
        //the letters is some other file
        [TestMethod]
        public async Task AWordsFile_IsWordsIniOrEndsInDashWordsIni()
        {
            await Verify(new[]
            {
                ("words.ini", "[app]\nvalue={|#0:{>nope.plain}|}\n"),
                ("Assets/App-WORDS.Ini", "[other]\nvalue={|#1:{>nope.dashed}|}\n"),
                ("passwords.ini", "[vault]\nvalue={>nope.passwords} {$HOME}\n"),
                ("keywords.ini", "[vault]\nvalue={>nope.keywords}\n"),
                ("app.words.ini", "[vault]\nvalue={>nope.dotted}\n"),
            },
                Unknown(0, "nope.plain"),
                Unknown(1, "nope.dashed"));
        }

        [TestMethod]
        [DataRow("words.ini", true)]
        [DataRow("WORDS.INI", true)]
        [DataRow("framework-words.ini", true)]
        [DataRow(@"Assets\x-Words.Ini", true)]
        [DataRow("Assets/words.ini", true)]
        [DataRow("passwords.ini", false)]
        [DataRow("app.words.ini", false)]
        [DataRow("-words.ini", false)]
        [DataRow("words.ini.bak", false)]
        [DataRow("words.init", false)]
        [DataRow("my-words.ini/settings.ini", false)]
        [DataRow(null, false)]
        public void AWordsFilesName_IsToldByItsNameAlone(string path, bool isWordsFile)
            => Assert.AreEqual(isWordsFile, WordsIniReader.IsWordsFile(path));

        //the runtime keeps a field its file ends in the middle of, so its words are checked
        [TestMethod]
        [DataRow("_")]
        [DataRow("\\")]
        [DataRow("\\\n")]
        public async Task AValueTheFileEndsInTheMiddleOf_IsChecked(string ending)
        {
            await Verify("[app]\nvalue=x\n[last]\nvalue=see {|#0:{>nope}|}" + ending,
                Unknown(0, "nope"));
        }

        //a field written again replaces the first, which no runtime renders
        [TestMethod]
        public async Task AValueALaterLineReplaces_IsNoValue()
        {
            await Verify(@"
[app]
value=old {>nope.replaced}
value-it=vecchio {>nope.replaced}
value#other=olds {>nope.replaced}
value=new {|#0:{>nope.kept}|}
value-IT=nuovo
value#Other=news
[app]
value-it=nuovissimo {|#1:{>nope.again}|}
",
                Unknown(0, "nope.kept"),
                Unknown(1, "nope.again"));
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

        //a host may hand over two texts under one path: each is read by its own words, and
        //neither's places are sought in the other
        [TestMethod]
        public async Task TwoFilesOfOnePath_AreEachCheckedByTheirOwnText()
        {
            var files = ImmutableArray.Create<AdditionalText>(
                new HandedOver("a-words.ini", "[app]\nvalue=x\n[pad]\nvalue=" + new string('p', 200) + "\n[late]\nvalue={>nope.first}\n"),
                new HandedOver("a-words.ini", "[other]\nvalue={>nope.second}\n"));
            var compilation = CSharpCompilation.Create(
                "Probe",
                new[] { CSharpSyntaxTree.ParseText("class C { }") },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var diagnostics = await compilation
                .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new WordsKeyAnalyzer()), new AnalyzerOptions(files))
                .GetAnalyzerDiagnosticsAsync();

            CollectionAssert.AreEquivalent(
                new[] { "PTL003 5,6 'nope.first' is not a known words key", "PTL003 1,6 'nope.second' is not a known words key" },
                diagnostics.Select(d => $"{d.Id} {d.Location.GetLineSpan().StartLinePosition} {d.GetMessage()}").ToList());
        }
    }
}
