using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.LocalizationAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    /// <summary>
    /// PTL001's reading of a value (SPEC: PTL001, What counts as localized): the shapes that
    /// hand a text on and add none of their own, so the text under them is what is judged.
    /// </summary>
    [TestClass]
    public class LocalizedReadingTests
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

public class Vm
{
    [PatTech.Localization.Localized] public string Title { get; set; }
    [PatTech.Localization.Localized] public string Caption { get; set; }
    public string Raw { get; set; }
    [PatTech.Localization.Localized] public string this[string key] => Source.Text();
    public string this[int index] => Source.Raw();
    public Vm Inner { get; set; }
    [PatTech.Localization.Localized] public string[] Lines;
    public string[] RawLines;
    [PatTech.Localization.Localized] public object Boxed;
    public object RawBoxed;
    [return: PatTech.Localization.Localized] public string Get() => Source.Text();
    public string GetRaw() => Source.Raw();
}

public static class Sink
{
    public static void Show([PatTech.Localization.Localized] string text) { }
}
";

        private static Task Verify(string source, params DiagnosticResult[] expected)
            => VerifyCS.VerifyAnalyzerAsync(source + Shared, expected);

        private static DiagnosticResult Shown(int location)
            => VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(location).WithArguments("text", "Show");

        private static DiagnosticResult Property(int location, string property)
            => VerifyCS.Diagnostic(LocalizationAnalyzer.PropertyAssignmentDiagnostic).WithLocation(location).WithArguments(property);

        [TestMethod]
        public async Task ANullConditionalRead_IsWhatItReads_InEachOfItsForms()
        {
            await Verify(@"
public class C
{
    static void M(Vm vm)
    {
        Sink.Show(vm?.Title);
        Sink.Show(vm?[""key""]);
        Sink.Show(vm?.Inner.Title);
        Sink.Show(vm?.Inner?.Title);
        Sink.Show(vm.Inner?.Title);
        Sink.Show(vm?.Get());
        Sink.Show(vm?.Lines[0]);
        Sink.Show(vm.Lines?[0]);
        vm.Title = vm.Inner?.Caption;

        Sink.Show({|#0:vm?.Raw|});
        Sink.Show({|#1:vm?[3]|});
        Sink.Show({|#2:vm?.Inner?.Raw|});
        Sink.Show({|#3:vm?.GetRaw()|});
        Sink.Show({|#4:vm.RawLines?[0]|});
        vm.Title = {|#5:vm.Inner?.Raw|};
    }
}
",
                Shown(0), Shown(1), Shown(2), Shown(3), Shown(4), Property(5, "Vm.Title"));
        }

        //a ?? b hands on one side or the other, so each is judged, and reported, on its own
        [TestMethod]
        public async Task ACoalesce_IsItsTwoSides_EachReportedOnItsOwn()
        {
            await Verify(@"
public class C
{
    static void M(Vm vm)
    {
        Sink.Show(vm.Title ?? Source.Text());
        Sink.Show(vm.Title ?? """");
        Sink.Show(vm?.Title ?? vm.Caption ?? Source.Text());
        vm.Title = vm.Caption ?? vm[""key""];
        var held = vm.Title ?? Source.Text();
        Sink.Show(held);

        Sink.Show(vm.Title ?? {|#0:""Raw fallback""|});
        Sink.Show({|#1:vm.Raw|} ?? Source.Text());
        Sink.Show(vm.Title ?? vm.Caption ?? {|#2:Source.Raw()|});
        Sink.Show({|#3:vm?.Raw|} ?? {|#4:""Raw after a ?.""|});
        vm.Title = vm.Caption ?? {|#5:vm.Raw|};
    }
}
",
                Shown(0), Shown(1), Shown(2), Shown(3), Shown(4), Property(5, "Vm.Title"));
        }

        //none of these is a text: the one under it, or beside it, is what is judged
        [TestMethod]
        public async Task AThrow_AnAs_AndAnAssignmentAsAValue_AddNoTextOfTheirOwn()
        {
            await Verify(@"
public class C
{
    static void M(Vm vm, Vm other, bool flag, int n)
    {
        Sink.Show(flag ? Source.Text() : throw new System.Exception());
        Sink.Show(n switch { 1 => Source.Text(), _ => throw new System.Exception() });
        Sink.Show(vm.Title ?? throw new System.Exception());
        Sink.Show(vm.Boxed as string);
        string held;
        Sink.Show(held = Source.Text());
        vm.Title = other.Caption = Source.Text();

        Sink.Show(flag ? {|#0:""Raw beside a throw""|} : throw new System.Exception());
        Sink.Show({|#1:vm.RawBoxed|} as string);
        Sink.Show(held = {|#2:""Raw assigned""|});
        vm.Title = other.Caption = {|#3:""Raw chained""|};
    }
}
",
                Shown(0), Shown(1), Shown(2),
                Property(3, "Vm.Title"), Property(3, "Vm.Caption"));
        }

        //a ??= b fills its target as = does, and used as a value it is a ?? b
        [TestMethod]
        public async Task ACoalesceAssignment_IsAnAssignment_AndAValueOfTwoSides()
        {
            await Verify(@"
public class C
{
    static void M(Vm vm)
    {
        vm.Title ??= Source.Text();
        Sink.Show(vm.Title ??= Source.Text());
        var kept = Source.Text();
        kept ??= Source.Text();
        Sink.Show(kept);

        vm.Title ??= {|#0:""Raw default""|};
        var held = Source.Text();
        held ??= ""Raw into a local"";
        Sink.Show({|#1:held|});
        var built = Source.Text();
        built += "" and more"";
        Sink.Show({|#2:built|});
    }
}
",
                Property(0, "Vm.Title"), Shown(1), Shown(2));
        }

        //a local judged raw is raw at each use, not at its first alone
        [TestMethod]
        public async Task ARawLocal_IsReportedAtEachUse()
        {
            await Verify(@"
public class C
{
    static void Say([PatTech.Localization.Localized] params string[] lines) { }

    static void M()
    {
        var raw = ""Raw"";
        Say({|#0:raw|}, {|#1:raw|}, Source.Text());
        Sink.Show({|#2:raw|});
        var text = Source.Text();
        Say(text, text);
    }
}
",
                VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(0).WithArguments("lines", "Say"),
                VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(1).WithArguments("lines", "Say"),
                Shown(2));
        }

        //record R([Localized] string Title) puts the attribute on the parameter alone: the
        //property it declares is marked with it
        [TestMethod]
        public async Task ARecordsParameterAndItsProperty_ShareTheMark()
        {
            await Verify(@"
namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }

public record R([PatTech.Localization.Localized] string Title);
public record P([property: PatTech.Localization.Localized] string Title);

public class C
{
    static void M(R r, P p)
    {
        Sink.Show(r.Title);
        Sink.Show(p.Title);
        var fine = r with { Title = Source.Text() };

        var made = new R({|#0:""Raw made""|});
        var copy = r with { Title = {|#1:""Raw copied""|} };
        var other = new P({|#2:""Raw to the property's parameter""|});
    }
}
",
                VerifyCS.Diagnostic(LocalizationAnalyzer.ConstructorParameterDiagnostic).WithLocation(0).WithArguments("Title", "R"),
                Property(1, "R.Title"),
                VerifyCS.Diagnostic(LocalizationAnalyzer.ConstructorParameterDiagnostic).WithLocation(2).WithArguments("Title", "P"));
        }

        //a marked parameter holds localized text for the whole of its method
        [TestMethod]
        public async Task AMarkedValueParameter_IsCheckedWhereItIsReassigned()
        {
            await Verify(@"
public class C
{
    static void E([PatTech.Localization.Localized] string text, [PatTech.Localization.Localized] string other, string unmarked)
    {
        other = Source.Text();
        other = other ?? """";
        unmarked = ""anything"";

        text = {|#0:""Raw into a marked parameter""|};
        Sink.Show(text);
    }
}
",
                VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(0).WithArguments("text", "E"));
        }

        //await task.ConfigureAwait(false) is the task awaited, and a pattern's variable is the
        //value it matched
        [TestMethod]
        public async Task AConfiguredAwait_AndAPatternsVariable_AreWhatTheyCarry()
        {
            await Verify(@"
using System.Threading.Tasks;
using PatTech.Localization;

public class C
{
    [Localized] static string Marked { get; set; }
    static string Unmarked { get; set; }
    [return: Localized] static Task<string> GetAsync() => Task.FromResult(Source.Text());
    static Task<string> RawAsync() => Task.FromResult(Source.Raw());

    static async Task M()
    {
        Sink.Show(await GetAsync().ConfigureAwait(false));
        if (Marked is { } text) Sink.Show(text);
        if (Marked is string typed) Sink.Show(typed);
        Sink.Show(Marked switch { { Length: > 0 } some => some, _ => """" });

        Sink.Show(await {|#0:RawAsync().ConfigureAwait(false)|});
        if (Unmarked is { } raw) Sink.Show({|#1:raw|});
    }
}
",
                Shown(0), Shown(1));
        }

        //a switch statement's case pattern is the value switched on, as an is pattern's is
        [TestMethod]
        public async Task ACasePatternsVariable_IsTheValueSwitchedOn()
        {
            await Verify(@"
using PatTech.Localization;

public class C
{
    [Localized] static string Marked { get; set; }
    static string Unmarked { get; set; }

    static void M()
    {
        switch (Marked)
        {
            case string text: Sink.Show(text); break;
        }
        switch (Unmarked)
        {
            case { Length: > 0 } raw: Sink.Show({|#0:raw|}); break;
        }
    }
}
",
                Shown(0));
        }

        //only the framework's ConfigureAwait is the task awaited another way: a method of the
        //name on a type of one's own answers to its own mark
        [TestMethod]
        public async Task AConfigureAwaitOfOnesOwn_AnswersToItsOwnMark()
        {
            await Verify(@"
using PatTech.Localization;

public class Translated
{
    [return: Localized(Origin = true)] public string ConfigureAwait(bool flag) => ""Ouvrir"";
}

public class Raw
{
    public string ConfigureAwait(bool flag) => ""raw"";
}

public class C
{
    static void M(Translated translated, [Localized] Raw raw)
    {
        Sink.Show(translated.ConfigureAwait(false));
        Sink.Show({|#0:raw.ConfigureAwait(false)|});
    }
}
",
                Shown(0));
        }

        //an array or a collection a local holds is what it was made with and what fills it after
        [TestMethod]
        public async Task ALocalsArray_IsWhatItWasMadeWith_AndWhatFillsIt()
        {
            await Verify(@"
using System.Collections.Generic;
using PatTech.Localization;

public class C
{
    static void Say([Localized] params string[] lines) { }
    static void All([Localized] IEnumerable<string> lines) { }

    static void M()
    {
        var filled = new string[2];
        filled[0] = Source.Text();
        filled[1] = Source.Text();
        Say(filled);
        var added = new List<string>();
        added.Add(Source.Text());
        All(added);

        var lines = new string[2];
        lines[0] = Source.Text();
        lines[1] = ""Raw filled"";
        Say({|#0:lines|});
        var list = new List<string>();
        list.Add(""Raw added"");
        All({|#1:list|});
    }
}
",
                VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(0).WithArguments("lines", "Say"),
                VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(1).WithArguments("lines", "All"));
        }

        //a local reached by two paths is judged once: judged again on each, thirty of these
        //lines would take longer than the build they sit in
        [TestMethod]
        [Timeout(120000)]
        public async Task ALocalReachedByTwoPaths_IsJudgedOnce()
        {
            var source = new System.Text.StringBuilder("public class C { static void M() { var x0 = Source.Text();\n");
            for (var i = 1; i <= 30; i++)
            {
                source.Append("var x").Append(i).Append(" = x").Append(i - 1).Append(" ?? x").Append(i - 1).Append(";\n");
            }
            source.Append("Sink.Show(x30); } }\n");
            await Verify(source.ToString());
        }
    }
}
