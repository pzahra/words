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
    public class WordsKeyAttribute : System.Attribute { public bool Prefix { get; set; } }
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

        //the compiler hands no operation action a local function's or a lambda's own attributes
        //and defaults, so the rule reads them off the syntax
        [TestMethod]
        public async Task ALocalFunctionsAndALambdasAttributesAndDefaults_AreChecked()
        {
            await Verify(@"
using System;
using PatTech.Localization;

[AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
public class KeyedAttribute : Attribute
{
    public KeyedAttribute([WordsKey] string key) { }
    [WordsKey] public string Other { get; set; }
}

public class C
{
    static void M()
    {
        [Keyed({|#0:""nope.function""|}, Other = {|#1:""nope.named""|})]
        [Keyed(""material.metals"")]
        void Local<[Keyed({|#2:""nope.type""|})] T>([Keyed({|#3:""nope.parameter""|})] int y) { }

        var lambda = [Keyed({|#4:""nope.lambda""|})] ([Keyed({|#5:""nope.its.parameter""|})] int z) => z;

        void Defaulted([WordsKey] string key = {|#6:""nope.default""|}, [WordsKey] string known = ""material.metals"", string unmarked = ""anything"") { }
        Defaulted();
        var defaulted = ([WordsKey] string key = {|#7:""nope.lambda.default""|}) => key;
        defaulted();
    }
}
",
                Unknown(0, "nope.function"),
                Unknown(1, "nope.named"),
                Unknown(2, "nope.type"),
                Unknown(3, "nope.parameter"),
                Unknown(4, "nope.lambda"),
                Unknown(5, "nope.its.parameter"),
                Unknown(6, "nope.default"),
                Unknown(7, "nope.lambda.default"));
        }

        //a marked object takes a string as a key and anything else as itself
        [TestMethod]
        public async Task AnArrayHandedToAMarkedObject_IsNoKeyAndNoArrayOfKeys()
        {
            await Verify(@"
using PatTech.Localization;

public static class C
{
    static void One([WordsKey] object key) { }
    static void Many([WordsKey] params object[] keys) { }

    static void M()
    {
        One(new[] { ""Hello"", ""World"" });
        One(new object[] { ""nope.boxed"", 5 });
        One(42);
        One(""material.metals"");
        One({|#0:""nope.one""|});
        Many(""material.metals"", {|#1:""nope.many""|}, 5, new[] { ""an array is an object here"" });
    }
}
",
                Unknown(0, "nope.one"),
                Unknown(1, "nope.many"));
        }

        [TestMethod]
        public async Task AParenthesizedKey_IsReportedParenthesesAndAll()
        {
            await Verify(@"
using PatTech.Localization;

public static class C
{
    static void Use([WordsKey] string key) { }

    static void M(string name)
    {
        Use({|#0:(""nope.parenthesized"")|});
        Use({|#1:((""nope."" + name))|});
        Use((""material.metals""));
    }
}
",
                Unknown(0, "nope.parenthesized"),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(1).WithArguments("nope."));
        }

        //each is a key as written, the arm the compiler would fold away among them
        [TestMethod]
        public async Task AnArmOfAConditionalOrASwitch_AndASideOfACoalesce_AreEachAKey()
        {
            await Verify(@"
using PatTech.Localization;

public static class C
{
    static void Use([WordsKey] string key) { }
    [WordsKey] static string Key { get; set; }

    static void M(bool flag, string built, int n)
    {
        Use(flag ? {|#0:""nope.arm""|} : ""material.metals"");
        Use(built ?? {|#1:""nope.side""|});
        Use(n switch { 1 => {|#2:""nope.switched""|}, 2 => ""material.metals"", _ => throw new System.Exception() });
        Key = flag ? ""material.metals"" : {|#3:""nope.assigned""|};
        Use(false ? {|#4:""nope.folded""|} : ""material.metals"");
        Use(flag ? ""material.metals"" : built);
        Use(flag ? {|#5:""nope."" + built|} : ""material.metals"");

        Key ??= {|#6:""nope.defaulted""|};
        Key ??= ""material.metals"";
    }
}
",
                Unknown(0, "nope.arm"),
                Unknown(1, "nope.side"),
                Unknown(2, "nope.switched"),
                Unknown(3, "nope.assigned"),
                Unknown(4, "nope.folded"),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(5).WithArguments("nope."),
                Unknown(6, "nope.defaulted"));
        }

        //record Item([WordsKey] string Key) puts the attribute on the parameter alone, and
        //[property: WordsKey] on the property alone: a mark on either is a mark on both
        [TestMethod]
        public async Task ARecordsParameterAndItsProperty_ShareTheMark()
        {
            await Verify(@"
using PatTech.Localization;

namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }

public record Item([WordsKey] string Key);
public record Marked([property: WordsKey] string Key = {|#0:""nope.default""|});
public record Plain(string Key);

public static class C
{
    static void M(Item item)
    {
        var made = new Item({|#1:""nope.created""|});
        var copy = item with { Key = {|#2:""nope.copied""|} };
        var marked = new Marked({|#3:""nope.property""|});
        var set = new Marked(""material.metals"") { Key = {|#4:""nope.set""|} };
        var known = item with { Key = ""material.metals"" };
        var plain = new Plain(""anything"") { Key = ""at all"" };
    }
}
",
                Unknown(0, "nope.default"),
                Unknown(1, "nope.created"),
                Unknown(2, "nope.copied"),
                Unknown(3, "nope.property"),
                Unknown(4, "nope.set"));
        }

        //arms with no type of their own take the marked object's, and a cast may stand around
        //them: each arm is still a key where it is a string
        [TestMethod]
        public async Task AnArmHandedToAMarkedObject_OrUnderACast_IsStillAKey()
        {
            await Verify(@"
using PatTech.Localization;

public class Binding { }

public static class C
{
    static void Obj([WordsKey] object key) { }
    static void Use([WordsKey] string key) { }
    [WordsKey] static object Either { get; set; }

    static void M(bool flag, int n, Binding binding)
    {
        Obj(flag ? {|#0:""nope.mixed""|} : 42);
        Obj(flag ? {|#1:""nope.binding""|} : binding);
        Obj(n switch { 1 => {|#2:""nope.switched""|}, _ => binding });
        Either = flag ? {|#3:""nope.assigned""|} : 1;
        Use((string)(flag ? {|#4:""nope.cast""|} : ""material.metals""));
        Obj(flag ? ""material.metals"" : binding);
        Obj(flag ? binding : null);
    }
}
",
                Unknown(0, "nope.mixed"),
                Unknown(1, "nope.binding"),
                Unknown(2, "nope.switched"),
                Unknown(3, "nope.assigned"),
                Unknown(4, "nope.cast"));
        }

        [TestMethod]
        public async Task AParenthesizedDefault_OnALocalFunctionAndALambda_IsChecked()
        {
            await Verify(@"
using PatTech.Localization;

public static class C
{
    static void M()
    {
        void Local([WordsKey] string key = {|#0:(""nope.local"")|}) { }
        var lambda = ([WordsKey] string key = {|#1:(""nope.lambda"")|}) => key;
    }
}
",
                Unknown(0, "nope.local"),
                Unknown(1, "nope.lambda"));
        }

        //the property and every constructor parameter that names it are one member, whichever
        //constructor carries the mark and wherever up the record's bases the property is
        [TestMethod]
        public async Task ARecordsMember_IsItsPropertyAndEveryParameterThatNamesIt()
        {
            await Verify(@"
using PatTech.Localization;

namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }

public record Two(string Key) { public Two([WordsKey] string Key, int n) : this(Key) { } }
public record Base([WordsKey] string Key);
public record Derived(string Key, int N) : Base(Key);
public record Stat(int N)
{
    public static string Default { get; set; }
    public Stat([WordsKey] string Default) : this(0) { }
}

public static class C
{
    static void M(Two two, Derived derived)
    {
        var a = new Two({|#0:""nope.two.plain""|});
        var b = new Two({|#1:""nope.two.marked""|}, 1);
        var c = two with { Key = {|#2:""nope.two.with""|} };
        var d = new Derived({|#3:""nope.derived.created""|}, 1);
        var e = derived with { Key = {|#4:""nope.derived.with""|} };
        var f = new Stat({|#5:""nope.static.parameter""|});
        Stat.Default = ""a static property is no part of the record's member"";
    }
}
",
                Unknown(0, "nope.two.plain"),
                Unknown(1, "nope.two.marked"),
                Unknown(2, "nope.two.with"),
                Unknown(3, "nope.derived.created"),
                Unknown(4, "nope.derived.with"),
                Unknown(5, "nope.static.parameter"));
        }

        //a base is a key's start: a key itself, or what some key lies under, and never a
        //stretch of letters that only begins one
        [TestMethod]
        public async Task AKeysBase_IsAKeyOrWhatAKeyLiesUnder()
        {
            await Verify(@"
using PatTech.Localization;

public interface IRenderer
{
    string Render(string text, [WordsKey(Prefix = true)] string baseKey = null);
}

public class Renderer : IRenderer
{
    public string Render(string text, string baseKey = null) => text;
    [WordsKey(Prefix = true)] public string Base { get; set; }

    static void M(Renderer renderer, string name)
    {
        renderer.Render(""x"", ""material"");
        renderer.Render(""x"", ""material.metals"");
        renderer.Render(""x"", """");
        renderer.Render(""x"");
        renderer.Render(""x"", ""material."" + name);
        renderer.Base = ""material"";
        renderer.Render(""x"", ""material."");
        renderer.Render(""x"", ""material.metals."");

        renderer.Render(""x"", {|#0:""materal""|});
        renderer.Render(""x"", {|#1:""mat""|});
        renderer.Render(""x"", {|#2:""material.metals.gold""|});
        renderer.Render(""x"", {|#3:""a b""|});
        renderer.Render(""x"", {|#4:""nope."" + name|});
        renderer.Base = {|#5:""nope""|};
    }
}
",
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(0).WithArguments("materal."),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(1).WithArguments("mat."),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(2).WithArguments("material.metals.gold."),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.InvalidKeyDiagnostic).WithLocation(3).WithArguments("a b"),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(4).WithArguments("nope."),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(5).WithArguments("nope."));
        }

        //a base's mark is found where the mark itself is: on a record's other half, and on
        //the interface a receiver implements through a member it inherits
        [TestMethod]
        public async Task ABasesMark_IsFoundWhereTheMarkIs()
        {
            await Verify(@"
using PatTech.Localization;

namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }

public record Param([WordsKey(Prefix = true)] string Key);
public record Prop([property: WordsKey(Prefix = true)] string Key);

public interface IRenderer { void Render([WordsKey(Prefix = true)] string key); }
public class Parent { public void Render(string key) { } }
public class Child : Parent, IRenderer { }

public class C
{
    static void M()
    {
        _ = new Param(""material"") with { Key = ""material"" };
        _ = new Prop(""material"");
        new Child().Render(""material"");

        _ = new Prop({|#0:""materal""|});
        new Child().Render({|#1:""materal""|});
    }
}
",
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(0).WithArguments("materal."),
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(1).WithArguments("materal."));
        }

        //a + of one's own makes what it likes of its operands, so its left is no key's start
        [TestMethod]
        public async Task AnOperatorOfOnesOwn_IsNoConcatenation()
        {
            await Verify(@"
using PatTech.Localization;

public class MenuKey
{
    public static string operator +(string name, MenuKey key) => ""material.metals"";
}

public class C
{
    static void Show([WordsKey] string key) { }

    static void M(string name)
    {
        Show(""internal-name"" + new MenuKey());
        Show({|#0:""nope."" + name|});
    }
}
",
                VerifyCS.Diagnostic(WordsKeyAnalyzer.UnknownKeyPrefixDiagnostic).WithLocation(0).WithArguments("nope."));
        }
    }
}
