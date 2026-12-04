using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.LocalizationAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// PTL001 past a call's arguments and a statement's assignments (SPEC: PTL001, Where it
    /// looks): a constructor's, an indexer's and an attribute's arguments, initializers and
    /// defaults, an array's elements, and a marked method's returns.
    /// </summary>
    [TestClass]
    public class LocalizedReachTests
    {
        private const string Shared = @"
namespace PatTech.Localization
{
    [System.AttributeUsage(
        System.AttributeTargets.Parameter
        | System.AttributeTargets.ReturnValue
        | System.AttributeTargets.Property
        | System.AttributeTargets.Field,
        AllowMultiple = false)]
    public class LocalizedAttribute : System.Attribute { }
}

public static class Source
{
    [return: PatTech.Localization.Localized] public static string Text() => string.Concat(""built"", "" up"");
    public static string Raw() => string.Concat(""not"", "" marked"");
}
";

        private static Task Verify(string source, params DiagnosticResult[] expected)
            => VerifyCS.VerifyAnalyzerAsync(source + Shared, expected);

        private static DiagnosticResult At(Microsoft.CodeAnalysis.DiagnosticDescriptor descriptor, int location, params object[] arguments)
            => VerifyCS.Diagnostic(descriptor).WithLocation(location).WithArguments(arguments);

        [TestMethod]
        public async Task AConstructorsArguments_AreChecked_ATargetTypedNewsToo()
        {
            await Verify(@"
using PatTech.Localization;

public class Banner
{
    public Banner([Localized] string title, string id = """") { }

    static void M()
    {
        var known = new Banner(Source.Text(), ""an-id"");
        var raw = new Banner({|#0:""Welcome""|});
        Banner typed = new({|#1:Source.Raw()|});
        Banner none = new("""");
    }
}
",
                At(LocalizationAnalyzer.ConstructorParameterDiagnostic, 0, "title", "Banner"),
                At(LocalizationAnalyzer.ConstructorParameterDiagnostic, 1, "title", "Banner"));
        }

        [TestMethod]
        public async Task AnIndexersArguments_AreChecked()
        {
            await Verify(@"
using PatTech.Localization;

public class Tips
{
    public int this[[Localized] string label] => label.Length;
    public int this[int index] => index;

    static int M(Tips tips, Tips maybe)
        => tips[Source.Text()] + tips[{|#0:""Save""|}] + tips[3] + (maybe?[{|#1:""Open""|}] ?? 0);
}
",
                At(LocalizationAnalyzer.IndexerParameterDiagnostic, 0, "label", "Tips"),
                At(LocalizationAnalyzer.IndexerParameterDiagnostic, 1, "label", "Tips"));
        }

        [TestMethod]
        public async Task AnAttributesArguments_AreChecked_AndOnlyNoTextPasses()
        {
            await Verify(@"
using PatTech.Localization;

[System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
public class CaptionAttribute : System.Attribute
{
    public CaptionAttribute([Localized] string text) { }
    [Localized] public string Tip { get; set; }
    public string Id { get; set; }
}

[Caption({|#0:""Files""|}, Tip = {|#1:""Every file""|}, Id = ""files"")]
[Caption("""", Tip = null)]
public class Page { }
",
                At(LocalizationAnalyzer.ConstructorParameterDiagnostic, 0, "text", "CaptionAttribute"),
                At(LocalizationAnalyzer.PropertyAssignmentDiagnostic, 1, "CaptionAttribute.Tip"));
        }

        [TestMethod]
        public async Task AnInitializerAndADefault_AreCheckedWhereTheyAreWritten()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    [Localized] string field = {|#0:""Raw field""|};
    [Localized] string built = Source.Text();
    [Localized] string none = """";
    [Localized] public string Property { get; set; } = {|#1:""Raw property""|};
    string unmarked = ""anything"";

    static void Show([Localized] string text = {|#2:""Raw default""|}, [Localized] string other = null) { }

    static void M()
    {
        Show();
        Show(Source.Text());
    }
}
",
                At(LocalizationAnalyzer.FieldAssignmentDiagnostic, 0, "C.field"),
                At(LocalizationAnalyzer.PropertyAssignmentDiagnostic, 1, "C.Property"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 2, "text", "Show"));
        }

        [TestMethod]
        public async Task AnObjectInitializerAndAWith_AreAssignments()
        {
            await Verify(@"
using PatTech.Localization;

public struct Held
{
    [Localized] public string Title { get; set; }
    public string Id { get; set; }
}

public class C
{
    static void M(Held held)
    {
        var made = new Held { Title = {|#0:""Raw made""|}, Id = ""an-id"" };
        var copy = held with { Title = {|#1:""Raw copied""|} };
        var known = held with { Title = Source.Text() };
    }
}
",
                At(LocalizationAnalyzer.PropertyAssignmentDiagnostic, 0, "Held.Title"),
                At(LocalizationAnalyzer.PropertyAssignmentDiagnostic, 1, "Held.Title"));
        }

        [TestMethod]
        public async Task AnArraysElements_AreEachAText_AndOnlyTheRawOnesLightUp()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    static void Say([Localized] params string[] lines) { }
    [Localized] static string[] held = { Source.Text(), {|#0:""Raw held""|} };

    static void M(string[] built)
    {
        Say(Source.Text(), {|#1:""Raw gathered""|});
        Say(new[] { Source.Text(), {|#2:""Raw array""|} });
        Say([Source.Text(), {|#3:""Raw collected""|}, .. built]);
        Say(new[] { Source.Text(), Source.Text() });
        Say();
    }
}
",
                At(LocalizationAnalyzer.FieldAssignmentDiagnostic, 0, "C.held"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 1, "lines", "Say"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 2, "lines", "Say"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 3, "lines", "Say"));
        }

        [TestMethod]
        public async Task AnExtensionsReceiver_IsItsFirstArgument()
        {
            await Verify(@"
using PatTech.Localization;

public static class Shouting
{
    public static void Shout([Localized] this string text) { }

    static void M()
    {
        Source.Text().Shout();
        {|#0:""Raw""|}.Shout();
    }
}
",
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 0, "text", "Shout"));
        }

        //an array is its elements wherever it stands, and one with none holds no text
        [TestMethod]
        public async Task AnArray_IsItsElements_UnderAConditional_InALocal_AndWhenEmpty()
        {
            await Verify(@"
using System.Collections.Generic;
using PatTech.Localization;

public class C
{
    static void Say([Localized] params string[] lines) { }
    static void Show([Localized] string text) { }

    [Localized] static string[] held;
    [Localized] static string[] none = new string[0];
    [Localized] static string[] sized = new string[3];
    [Localized] static string[] empty = System.Array.Empty<string>();
    [Localized] static List<string> list = new List<string>();
    [Localized] static List<string> typed = new();
    [Localized] static List<string> filled = new List<string> { Source.Text(), {|#0:""Raw listed""|} };
    [Localized] static List<string> copied = {|#1:new List<string>(new[] { ""Raw copied"" })|};

    static void M(bool flag)
    {
        Say(flag ? new[] { Source.Text() } : new[] { Source.Text(), {|#2:""Raw arm""|} });
        var lines = new[] { Source.Text() };
        Say(lines);
        string[] written = { Source.Text() };
        Say(written);
        var raw = new[] { Source.Text(), ""Raw held"" };
        Say({|#3:raw|});
        Say([]);

        Show(held[0]);
        held[0] = {|#4:""Raw element""|};
        held[1] = Source.Text();
    }
}
",
                At(LocalizationAnalyzer.FieldAssignmentDiagnostic, 0, "C.filled"),
                At(LocalizationAnalyzer.FieldAssignmentDiagnostic, 1, "C.copied"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 2, "lines", "Say"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 3, "lines", "Say"),
                At(LocalizationAnalyzer.FieldAssignmentDiagnostic, 4, "C.held"));
        }

        //the compiler hands no operation action a local function's or a lambda's own attributes
        //and defaults, so the rule reads them off the syntax
        [TestMethod]
        public async Task ALocalFunctionsAndALambdasAttributesAndDefaults_AreChecked()
        {
            await Verify(@"
using PatTech.Localization;

[System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
public class CaptionAttribute : System.Attribute
{
    public CaptionAttribute([Localized] string text) { }
    [Localized] public string Tip { get; set; }
}

public class C
{
    static void Show([Localized] string text) { }

    static void M()
    {
        [Caption({|#0:""Raw on a local function""|}, Tip = {|#1:""Raw tip""|})]
        [Caption("""")]
        void Local([Caption({|#2:""Raw on its parameter""|})] int p, [Localized] string text = {|#3:""Raw local default""|}, [Localized] string none = null)
        {
            Show(text);
        }
        Local(1);

        var lambda = [Caption({|#4:""Raw on a lambda""|})] ([Localized] string text = {|#5:""Raw lambda default""|}) => text;
        lambda();
    }
}
",
                At(LocalizationAnalyzer.ConstructorParameterDiagnostic, 0, "text", "CaptionAttribute"),
                At(LocalizationAnalyzer.PropertyAssignmentDiagnostic, 1, "CaptionAttribute.Tip"),
                At(LocalizationAnalyzer.ConstructorParameterDiagnostic, 2, "text", "CaptionAttribute"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 3, "text", "Local"),
                At(LocalizationAnalyzer.ConstructorParameterDiagnostic, 4, "text", "CaptionAttribute"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 5, "text", "lambda"));
        }

        //a marked out parameter hands text out as a marked return does: what the method assigns
        //to it is checked, and the local it fills at a call holds localized text
        [TestMethod]
        public async Task AMarkedOutParameter_IsCheckedWhereItIsAssigned_AndFillsALocalAtACall()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    static void Show([Localized] string text) { }

    static bool TryGet([Localized] out string text) { text = Source.Text(); return true; }
    static bool TryRaw(out string text) { text = Source.Raw(); return true; }
    static bool Assigns([Localized] out string text) { text = {|#0:""Raw out""|}; return true; }
    static bool Builds([Localized] out string text) { text = {|#1:Source.Raw()|}; return true; }
    static bool HandsOn([Localized] out string text) => TryGet(out text);
    static bool None([Localized] out string text) { text = null; return false; }

    static void M()
    {
        if (TryGet(out var got)) Show(got);
        string declared;
        if (TryGet(out declared)) Show(declared);

        if (TryRaw(out var raw)) Show({|#2:raw|});
        TryGet(out var changed);
        changed = ""Raw after"";
        Show({|#3:changed|});
        TryGet(out var both);
        TryRaw(out both);
        Show({|#4:both|});
    }

    static void Arrow() => Show(TryGet(out var text) ? text : """");
}
",
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 0, "text", "Assigns"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 1, "text", "Builds"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 2, "text", "Show"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 3, "text", "Show"),
                At(LocalizationAnalyzer.MethodParameterDiagnostic, 4, "text", "Show"));
        }

        //top-level statements have no block, and their locals are traced all the same
        [TestMethod]
        public async Task ALocalOfTheTopLevelStatements_IsTracedThroughThem()
        {
            var test = new VerifyCS.Test();
            test.TestState.OutputKind = Microsoft.CodeAnalysis.OutputKind.ConsoleApplication;
            test.TestState.Sources.Add(@"
var text = Source.Text();
Sink.Show(text);
var changed = Source.Text();
changed = ""Raw at the top level"";
Sink.Show({|#0:changed|});

public static class Sink
{
    public static void Show([PatTech.Localization.Localized] string text) { }
}
" + Shared);
            test.ExpectedDiagnostics.Add(At(LocalizationAnalyzer.MethodParameterDiagnostic, 0, "text", "Show"));
            await test.RunAsync(System.Threading.CancellationToken.None);
        }

        //a marked method is where text becomes localized as often as where it is passed on,
        //so only a constant, which can be no translation, is reported
        [TestMethod]
        public async Task AMarkedMethodsReturn_IsReportedOnlyForAConstant()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    const string Brand = ""Words"";

    [return: Localized] static string Title() => {|#0:""Dashboard""|};
    [return: Localized] static string Named() { return {|#1:Brand|}; }
    [return: Localized] static string Either(bool raw) => raw ? {|#2:""Raw arm""|} : Source.Text();
    [return: Localized] static string Folded() => {|#3:""Dash"" + ""board""|};

    [return: Localized] static string Built() => Source.Raw();
    [return: Localized] static string Joined(string a) => string.Join("" "", a, a);
    [return: Localized] static string Marked(string id) => $""#{id}#"";
    [return: Localized] static string Passed() => Source.Text();
    [return: Localized] static string None() => """";
    static string Unmarked() => ""anything"";
    [Localized] static string Property => ""a getter is taken at its word"";

    [return: Localized]
    static string Outer()
    {
        System.Func<string> inner = () => ""a lambda's own"";
        [return: Localized] static string Local() => {|#4:""A local's""|};
        return inner() + Local();
    }
}
",
                At(LocalizationAnalyzer.ReturnDiagnostic, 0, "Title"),
                At(LocalizationAnalyzer.ReturnDiagnostic, 1, "Named"),
                At(LocalizationAnalyzer.ReturnDiagnostic, 2, "Either"),
                At(LocalizationAnalyzer.ReturnDiagnostic, 3, "Folded"),
                At(LocalizationAnalyzer.ReturnDiagnostic, 4, "Local"));
        }
    }
}
