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
