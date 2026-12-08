using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.LocalizationAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// PTL001 on what a marked member hands back (SPEC: Origins): a plain mark is a promise
    /// that is checked, and <c>Origin = true</c> says the member makes its text.
    /// </summary>
    [TestClass]
    public class LocalizedOriginTests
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
    public class LocalizedAttribute : System.Attribute { public bool Origin { get; set; } }
}

public static class Source
{
    [return: PatTech.Localization.Localized(Origin = true)] public static string Text() => string.Concat(""built"", "" up"");
    public static string Raw() => string.Concat(""not"", "" marked"");
}

public static class Sink
{
    public static void Show([PatTech.Localization.Localized] string text) { }
}
";

        private static Task Verify(string source, params DiagnosticResult[] expected)
            => VerifyCS.VerifyAnalyzerAsync(source + Shared, expected);

        private static DiagnosticResult Return(int location, string method)
            => VerifyCS.Diagnostic(LocalizationAnalyzer.ReturnDiagnostic).WithLocation(location).WithArguments(method);

        private static DiagnosticResult Getter(int location, string property)
            => VerifyCS.Diagnostic(LocalizationAnalyzer.GetterDiagnostic).WithLocation(location).WithArguments(property);

        private static DiagnosticResult Property(int location, string property)
            => VerifyCS.Diagnostic(LocalizationAnalyzer.PropertyAssignmentDiagnostic).WithLocation(location).WithArguments(property);

        private static DiagnosticResult Parameter(int location, string parameter, string method)
            => VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(location).WithArguments(parameter, method);

        [TestMethod]
        public async Task APlainMethodsReturn_IsCheckedAsAnArgumentIs()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    const string Brand = ""Words"";
    [Localized] static string Marked { get; set; }

    [return: Localized] static string Literal() => {|#0:""Dashboard""|};
    [return: Localized] static string Named() { return {|#1:Brand|}; }
    [return: Localized] static string Interpolated(int n) => {|#2:$""{n} files""|};
    [return: Localized] static string Joined() => {|#3:Marked + "": "" + Marked|};
    [return: Localized] static string Formatted(int n) => {|#4:string.Format(Marked, n)|};
    [return: Localized] static string Unmarked() => {|#5:Source.Raw()|};
    [return: Localized] static string Either(bool raw) => raw ? {|#6:""Raw arm""|} : Source.Text();

    [return: Localized] static string Passed() => Source.Text();
    [return: Localized] static string Member() => Marked;
    [return: Localized] static string None() => """";
    [return: Localized] static string Nothing() => null;
    [return: Localized] static string Traced() { var text = Source.Text(); return text; }
    static string NoMark() => ""anything"";

    [return: Localized]
    static string Outer()
    {
        System.Func<string> inner = () => ""a lambda answers to no mark"";
        [return: Localized] static string Local() => {|#7:""A local function's own""|};
        inner();
        return Local();
    }
}
",
                Return(0, "Literal"), Return(1, "Named"), Return(2, "Interpolated"), Return(3, "Joined"),
                Return(4, "Formatted"), Return(5, "Unmarked"), Return(6, "Either"), Return(7, "Local"));
        }

        //an origin makes its text: nothing it returns is looked at, and a call to it counts as
        //localized as any marked call does
        [TestMethod]
        public async Task AnOrigin_IsNotChecked_AndCountsAsLocalized()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    const string Brand = ""Words"";

    [return: Localized(Origin = true)] static string Literal() => ""Dashboard"";
    [return: Localized(Origin = true)] static string Named() => Brand;
    [return: Localized(Origin = true)] static string Interpolated(int n) => $""{n} files"";
    [return: Localized(Origin = true)] static string Unmarked() => Source.Raw();
    [return: Localized(Origin = false)] static string NotOne() => {|#0:""Origin = false is the plain mark""|};

    static void M()
    {
        Sink.Show(Literal());
        Sink.Show(Interpolated(3));
        Sink.Show(NotOne());
    }
}
",
                Return(0, "NotOne"));
        }

        [TestMethod]
        public async Task AGetter_IsCheckedAsAReturnIs_AndAnOriginsIsNot()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    string raw = ""raw"";

    [Localized] string Plain => {|#0:""A raw getter""|};
    [Localized] string Block { get { return {|#1:raw|}; } set { } }
    [Localized] string this[int index] => {|#2:raw|};
    [Localized] string Passes => Source.Text();
    [Localized] string Auto { get; set; }

    [Localized(Origin = true)] string Made => ""An origin's getter"";
    [Localized(Origin = true)] string MadeToo { get { return raw; } set { raw = value; } }
    [Localized(Origin = true)] string this[string key] => ""#"" + key + ""#"";

    void M()
    {
        Sink.Show(Made);
        Sink.Show(this[""key""]);
        Auto = Source.Text();
        MadeToo = {|#3:""Raw assigned to an origin's property""|};
    }
}
",
                Getter(0, "C.Plain"), Getter(1, "C.Block"), Getter(2, "C.this[int]"), Property(3, "C.MadeToo"));
        }

        //a string is checked, and an array or a collection written out; a Task made by hand
        //and a query are taken at the mark's word
        [TestMethod]
        public async Task WhatIsChecked_IsText()
        {
            await Verify(@"
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PatTech.Localization;

public class C
{
    [Localized] static string[] Lines;

    [return: Localized] static async Task<string> Later() { await Task.Yield(); return {|#0:""Raw later""|}; }
    [return: Localized] static IEnumerable<string> Each() { yield return Source.Text(); yield return {|#1:""Raw yielded""|}; }
    [return: Localized] static string[] Written() => new[] { Source.Text(), {|#2:""Raw element""|} };
    [return: Localized] static object Boxed() => {|#3:""Raw boxed""|};

    [return: Localized] static async Task<string> LaterFine() { await Task.Yield(); return Source.Text(); }
    [return: Localized] static IEnumerable<string> All() { foreach (var line in Lines) yield return line; }
    [return: Localized] static Task<string> ByHand() => Task.FromResult(""taken at the mark's word"");
    [return: Localized] static IEnumerable<string> Queried(string[] raw) => raw.Select(line => line);
}
",
                Return(0, "Later"), Return(1, "Each"), Return(2, "Written"), Return(3, "Boxed"));
        }

        //a member that carries no mark answers to the one it overrides or implements, plain or
        //origin as that one is; its own mark comes first, and of two interfaces' the plain holds
        [TestMethod]
        public async Task AMemberWithNoMarkOfItsOwn_AnswersToTheOneItOverridesOrImplements()
        {
            await Verify(@"
using PatTech.Localization;

public interface IDialog
{
    [Localized] string Title { get; }
    [return: Localized] string Describe();
    void Show([Localized] string text);
}

public interface IProvider
{
    [Localized(Origin = true)] string this[string key] { get; }
    [return: Localized(Origin = true)] string Get(string key);
}

public class Save : IDialog
{
    public string Title => {|#0:""Save""|};
    public string Describe() => {|#1:""Saves the file""|};
    public void Show(string text) { }
}

public class Open : IDialog
{
    [Localized(Origin = true)] public string Title => ""Open"";
    [return: Localized(Origin = true)] public string Describe() => ""Opens a file"";
    public void Show(string text) { }
}

public class Echo : IProvider
{
    public string this[string key] => ""#"" + key + ""#"";
    public string Get(string key) => ""#"" + key + ""#"";
}

public class Strict : IProvider
{
    [Localized] public string this[string key] => {|#2:""its own plain mark comes first""|};
    public string Get(string key) => Source.Raw();
}

public abstract class Base
{
    [Localized] public abstract string Caption { get; }
    [return: Localized] public virtual string Tip() => Source.Text();
}

public class Derived : Base
{
    public override string Caption => {|#3:""Raw caption""|};
    public override string Tip() => {|#4:""Raw tip""|};
}

public class Further : Derived
{
    public override string Caption => {|#5:""Raw at any remove""|};
}

public interface IPlain { [Localized] string Name { get; } }
public interface IMade { [Localized(Origin = true)] string Name { get; } }

public class Both : IPlain, IMade
{
    public string Name => {|#6:""the plain one holds""|};
}

public class C
{
    static void M(Save save, Echo echo, Derived derived)
    {
        Sink.Show(save.Title);
        Sink.Show(save.Describe());
        Sink.Show(echo[""key""]);
        Sink.Show(echo.Get(""key""));
        Sink.Show(derived.Caption);
        save.Show({|#7:""Raw to an implementation's parameter""|});
    }
}
",
                Getter(0, "Save.Title"), Return(1, "Describe"), Getter(2, "Strict.this[string]"),
                Getter(3, "Derived.Caption"), Return(4, "Tip"), Getter(5, "Further.Caption"),
                Getter(6, "Both.Name"), Parameter(7, "text", "Show"));
        }

        //inside a marked property's accessors, value and field are the property's own text
        [TestMethod]
        public async Task InAMarkedPropertysAccessors_ValueAndField_AreItsText()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    [Localized] string title;
    string unmarked;

    [Localized] string Backed { get => title; set => title = value; }
    [Localized] string Kept { get => field; set => field = value; }
    [Localized] string Lazy => field ??= Source.Text();
    [Localized] string Shown { get => title; set { title = value; Sink.Show(value); } }
    string Unmarked { get => unmarked; set => unmarked = value; }

    [Localized] string Prefixed { get => field; set => field = {|#0:""raw: "" + value|}; }
    string Leaks { get => unmarked; set => Sink.Show({|#1:value|}); }
}
",
                Property(0, "C.Prefixed"), Parameter(1, "text", "Show"));
        }

        //a marked out hands text out as a return does: a plain one is checked where it is
        //assigned and where it is handed on, an origin's in neither
        [TestMethod]
        public async Task APlainOut_IsCheckedWhereAssignedAndWhereHandedOn_AnOriginsInNeither()
        {
            await Verify(@"
using System.Collections.Generic;
using PatTech.Localization;

public class C
{
    static Dictionary<string, string> words = new Dictionary<string, string>();

    static bool TryRaw(out string text) { text = Source.Raw(); return true; }
    static bool TryMarked([Localized] out string text) { text = Source.Text(); return true; }
    static void Swap(ref string text) { }

    static bool Plain([Localized] out string text) { text = {|#0:""Raw out""|}; return true; }
    static bool HandsToRaw([Localized] out string text) => TryRaw(out {|#1:text|});
    static bool Reads(string key, [Localized] out string text) => words.TryGetValue(key, out {|#2:text|});
    static void ByRef([Localized] ref string text) { Swap(ref {|#3:text|}); }
    static bool HandsOn([Localized] out string text) => TryMarked(out text);

    static bool Made([Localized(Origin = true)] out string text) { text = ""an origin's out""; return true; }
    static bool MadeFrom(string key, [Localized(Origin = true)] out string text) => words.TryGetValue(key, out text);

    static void M()
    {
        if (Made(out var made)) Sink.Show(made);
        if (MadeFrom(""key"", out var read)) Sink.Show(read);
    }
}
",
                Parameter(0, "text", "Plain"), Parameter(1, "text", "HandsToRaw"),
                Parameter(2, "text", "Reads"), Parameter(3, "text", "ByRef"));
        }

        //Origin speaks for what a member hands out: on a value parameter or a field it says
        //nothing, and the mark holds as a plain one
        [TestMethod]
        public async Task OriginOnAValueParameterOrAField_ChangesNothing()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    [Localized(Origin = true)] string field;

    void Take([Localized(Origin = true)] string text) { text = {|#0:""Raw into a value parameter""|}; }

    void M()
    {
        field = {|#1:""Raw into a field""|};
        Take({|#2:""Raw argument""|});
        Sink.Show(field);
    }
}
",
                Parameter(0, "text", "Take"),
                VerifyCS.Diagnostic(LocalizationAnalyzer.FieldAssignmentDiagnostic).WithLocation(1).WithArguments("C.field"),
                Parameter(2, "text", "Take"));
        }

        //value is the setter's last parameter: an indexer's index is a key or a number, no text
        [TestMethod]
        public async Task AnIndexersIndex_IsNoPartOfItsText()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    [Localized] string title;

    [Localized] string this[string key]
    {
        get => title;
        set { Sink.Show({|#0:key|}); title = {|#1:key|}; title = value; }
    }
}
",
                Parameter(0, "text", "Show"),
                VerifyCS.Diagnostic(LocalizationAnalyzer.FieldAssignmentDiagnostic).WithLocation(1).WithArguments("C.title"));
        }

        //Origin speaks for an out alone, so a ref's is held as a plain mark; and a mark on the
        //backing field itself is the field's, not the property's
        [TestMethod]
        public async Task OriginOnARef_AndAMarkOnTheBackingField_HoldAsWritten()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    static void Swap(ref string text) { }
    static void Made([Localized(Origin = true)] ref string text) { Swap(ref {|#0:text|}); }

    [field: Localized] string Kept { get => field; set => field = {|#1:""Raw to the field""|}; }
}
",
                Parameter(0, "text", "Made"),
                VerifyCS.Diagnostic(LocalizationAnalyzer.FieldAssignmentDiagnostic).WithLocation(1).WithArguments("C.Kept.field"));
        }

        //a written array is text wherever it stands in what is returned, and only where its
        //elements are strings
        [TestMethod]
        public async Task AWrittenArray_IsCheckedUnderAnArmASideAndACast_WhereItHoldsStrings()
        {
            await Verify(@"
using System.Collections.Generic;
using PatTech.Localization;

public class Label { public Label([Localized] string text) { } }

public class C
{
    [Localized] static string[] lines;

    [return: Localized] static string[] Arm(bool b) => b ? new[] { {|#0:""Raw arm""|} } : lines;
    [return: Localized] static string[] Side() => lines ?? new[] { {|#1:""Raw side""|} };
    [return: Localized] static string[] Switched(int n) => n switch { 0 => new[] { {|#2:""Raw switched""|} }, _ => lines };
    [return: Localized] static IEnumerable<string> Cast() => (IEnumerable<string>)new[] { {|#3:""Raw cast""|} };

    [return: Localized] static Label[] Labels() => new[] { new Label(Source.Text()) };
    [return: Localized] static List<Label> Listed() => new() { new Label(Source.Text()) };
    [return: Localized] static object[] Row() => new object[] { Source.Text(), 42 };
}
",
                Return(0, "Arm"), Return(1, "Side"), Return(2, "Switched"), Return(3, "Cast"));
        }

        //a getter answers to its own return's mark, then to its property's, then to what its
        //accessor overrides; and a property whose getter is marked reads as localized
        [TestMethod]
        public async Task AGettersMark_IsItsOwnThenItsPropertysThenItsAccessors()
        {
            await Verify(@"
using PatTech.Localization;

public abstract class Base { public abstract string Title { [return: Localized] get; } }
public class Made : Base { [Localized(Origin = true)] public override string Title => ""its own origin mark""; }
public class Plain : Base { public override string Title => {|#0:""Raw under an accessor's mark""|}; }

public class C
{
    public string Marked { [return: Localized] get { return {|#1:""Raw from an accessor""|}; } }

    static void M(C c, Made made, Plain plain)
    {
        Sink.Show(c.Marked);
        Sink.Show(made.Title);
        Sink.Show(plain.Title);
    }
}
",
                Getter(0, "Plain.Title"), Getter(1, "C.Marked"));
        }

        //an arm that is no text, a number or a held array, is taken at the mark's word, as a
        //whole return of it would be; the text arms beside it are still checked
        [TestMethod]
        public async Task AReturnsArmThatIsNoText_IsTakenAtTheMarksWord()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    [return: Localized] static object Mixed(bool b) => b ? Source.Text() : 42;
    [return: Localized] static string[] Lines(bool b, string[] held) => b ? new[] { Source.Text() } : held;
    [return: Localized] static object Switched(int n) => n switch { 0 => Source.Text(), _ => n };
    [return: Localized] static object Raw(bool b) => b ? {|#0:""Raw arm""|} : 42;
}
",
                Return(0, "Raw"));
        }

        [TestMethod]
        public async Task OfTwoInterfacesMarks_ThePlainOneHolds_InEitherOrder()
        {
            await Verify(@"
using PatTech.Localization;

public interface IPlain { [Localized] string Name { get; } }
public interface IMade { [Localized(Origin = true)] string Name { get; } }

public class PlainFirst : IPlain, IMade { public string Name => {|#0:""plain first""|}; }
public class MadeFirst : IMade, IPlain { public string Name => {|#1:""made first""|}; }
public class MadeAlone : IMade { public string Name => ""an origin by its interface""; }
",
                Getter(0, "PlainFirst.Name"), Getter(1, "MadeFirst.Name"));
        }

        //a member a class inherits from a base that knows nothing of the interface answers to
        //no mark: a class that declares it itself answers to the interface's
        [TestMethod]
        public async Task AMemberInheritedFromAnUnmarkedBase_AnswersToNoMark_UntilTheClassDeclaresIt()
        {
            await Verify(@"
using System.Collections.Generic;
using PatTech.Localization;

public interface IProvider
{
    bool TryGetValue(string key, [Localized(Origin = true)] out string value);
}

public class Inherits : Dictionary<string, string>, IProvider { }

public class Declares : Dictionary<string, string>, IProvider
{
    public new bool TryGetValue(string key, out string value) => base.TryGetValue(key, out value);
}

public class C
{
    static void M(Inherits inherits, Declares declares, IProvider provider)
    {
        if (declares.TryGetValue(""key"", out var declared)) Sink.Show(declared);
        if (provider.TryGetValue(""key"", out var provided)) Sink.Show(provided);
        if (inherits.TryGetValue(""key"", out var inherited)) Sink.Show({|#0:inherited|});
    }
}
",
                Parameter(0, "text", "Show"));
        }
    }
}
