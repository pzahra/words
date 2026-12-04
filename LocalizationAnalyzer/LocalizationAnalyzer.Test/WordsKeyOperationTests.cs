using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Threading;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.WordsKeyAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// PTL002 on the shapes only the compiler's operations show (SPEC: PTL002, The call shapes): a
    /// target-typed <c>new</c>, a default, a <c>params</c> array's or a collection expression's
    /// elements, and an initializer.
    /// </summary>
    [TestClass]
    public class WordsKeyOperationTests
    {
        private const string AttributeSource = @"
namespace PatTech.Localization
{
    [System.AttributeUsage(System.AttributeTargets.Parameter | System.AttributeTargets.Property | System.AttributeTargets.Field)]
    public class WordsKeyAttribute : System.Attribute { }
}
";

        private const string WordsIni = @"
[material]
[.metals]
value=METALS
";

        private static async Task Verify(string source, params DiagnosticResult[] expected)
        {
            var test = new VerifyCS.Test();
            test.TestState.Sources.Add(AttributeSource);
            test.TestState.Sources.Add(source);
            test.TestState.AdditionalFiles.Add(("helios-words.ini", WordsIni));
            test.ExpectedDiagnostics.AddRange(expected);
            await test.RunAsync(CancellationToken.None);
        }

        private static DiagnosticResult Unknown(int location, string key)
            => VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyDiagnostic).WithLocation(location).WithArguments(key);

        [TestMethod]
        public async Task ATargetTypedNew_IsACreation()
        {
            await Verify(@"
using PatTech.Localization;

public class Keyed
{
    public Keyed([WordsKey] string key) { }

    static void M()
    {
        Keyed known = new(""material.metals"");
        Keyed unknown = new({|#0:""nope.created""|});
    }
}
",
                Unknown(0, "nope.created"));
        }

        [TestMethod]
        public async Task ADefault_IsCheckedWhereItIsWritten_NotOnEachCall()
        {
            await Verify(@"
using PatTech.Localization;

public class Lookup
{
    public string this[[WordsKey] string key = {|#0:""nope.indexed""|}] => key;
}

public class C
{
    static void Show([WordsKey] string key = {|#1:""nope.default""|}) { }
    static void Fine([WordsKey] string key = ""material.metals"") { }
    static void Plain(string notAKey = ""anything"") { }

    static void M()
    {
        Show();
        Show();
        Show(""material.metals"");
        Fine();
        Plain();
    }
}
",
                Unknown(0, "nope.indexed"),
                Unknown(1, "nope.default"));
        }

        [TestMethod]
        public async Task ADefaultAnotherAssemblyWrites_IsCheckedOnTheCall()
        {
            var test = new VerifyCS.Test();
            test.TestState.Sources.Add(@"
public class C
{
    static void M()
    {
        {|#0:Library.Show()|};
        Library.Show(""material.metals"");
        Library.Fine();
        var made = {|#1:new Library.Made()|};
    }
}
");
            test.TestState.AdditionalFiles.Add(("helios-words.ini", WordsIni));
            test.TestState.AdditionalProjects["Library"].Sources.Add(AttributeSource);
            test.TestState.AdditionalProjects["Library"].Sources.Add(@"
using PatTech.Localization;

public static class Library
{
    public static void Show([WordsKey] string key = ""library.default"") { }
    public static void Fine([WordsKey] string key = ""material.metals"") { }

    public class Made
    {
        public Made([WordsKey] string key = ""library.made"") { }
    }
}
");
            test.TestState.AdditionalProjectReferences.Add("Library");
            test.ExpectedDiagnostics.Add(Unknown(0, "library.default"));
            test.ExpectedDiagnostics.Add(Unknown(1, "library.made"));
            await test.RunAsync(CancellationToken.None);
        }

        [TestMethod]
        public async Task AnArraysElements_AreEachAKey_GatheredOrWrittenOut()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    static void Many([WordsKey] params string[] keys) { }
    static void Listed([WordsKey] string[] keys) { }
    [WordsKey] static string[] Held = { ""material.metals"", {|#0:""nope.held""|} };

    static void M(string[] built, string one)
    {
        Many();
        Many(""material.metals"", {|#1:""nope.gathered""|});
        Many(new[] { ""material.metals"", {|#2:""nope.array""|} });
        Many([""material.metals"", {|#3:""nope.collected""|}, .. built]);
        Many(built);
        Many(one, {|#4:""bogus."" + one|});
        Listed(new string[] { {|#5:""nope.listed""|} });
        Listed([]);
    }
}
",
                Unknown(0, "nope.held"),
                Unknown(1, "nope.gathered"),
                Unknown(2, "nope.array"),
                Unknown(3, "nope.collected"),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(4).WithArguments("bogus."),
                Unknown(5, "nope.listed"));
        }

        [TestMethod]
        public async Task AnInitializer_IsCheckedAsAnAssignmentIs()
        {
            await Verify(@"
using PatTech.Localization;

public struct Held
{
    [WordsKey] public string Key { get; set; }
}

public class C
{
    [WordsKey] static string Field = {|#0:""nope.field""|};
    [WordsKey] const string Constant = {|#1:""nope.constant""|};
    [WordsKey] public static string Property { get; set; } = {|#2:""nope.property""|};
    [WordsKey] static string Known = ""material.metals"";
    static string Unmarked = ""anything"";

    static void M(Held held)
    {
        var made = new Held { Key = {|#3:""nope.made""|} };
        var copy = held with { Key = {|#4:""nope.copied""|} };
        var known = held with { Key = ""material.metals"" };
    }
}
",
                Unknown(0, "nope.field"),
                Unknown(1, "nope.constant"),
                Unknown(2, "nope.property"),
                Unknown(3, "nope.made"),
                Unknown(4, "nope.copied"));
        }
    }
}
