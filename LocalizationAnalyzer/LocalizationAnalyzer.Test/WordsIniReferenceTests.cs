using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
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
value={0} {0#word}, {Count#.n}, {>word#other} and {>word#many}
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
value={|#6:{>word#few}|} {|#7:{>word#one}|} {|#8:{>nope#other}|}
",
                Unknown(0, "nope"),
                Unknown(1, "app.missing"),
                Unknown(2, "nope.it"),
                Unknown(3, "$none"),
                Unknown(4, "nothing"),
                Unknown(5, "app.n"),
                Unknown(6, "word#few"),
                Unknown(7, "word#one"),
                Unknown(8, "nope#other"));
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
    }
}
