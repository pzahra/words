using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using VerifyCS = LocalizationAnalyzer.Test.CSharpAnalyzerVerifier<
    LocalizationAnalyzer.LocalizationAnalyzer>;

namespace LocalizationAnalyzer.Test
{
    [TestClass]
    public class LocalVariableTrackingTests
    {
        /// <summary>The [Localized] attribute plus a small API with localized/non-localized members.</summary>
        private const string Boilerplate = @"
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

public partial class T
{
    public static void Test([PatTech.Localization.Localized] string x, string y) { }
    [PatTech.Localization.Localized] public static string Loc => """";
    public static string Plain => """";
}
";

        [TestMethod]
        public async Task LocalHoldingLocalizedValue_IsNotFlagged()
        {
            // The gap this closes: a local used as an intermediary for a localized value.
            var source = @"
public partial class T
{
    static void M()
    {
        var s = Loc;
        Test(s, s);
    }
}
" + Boilerplate;
            await VerifyCS.VerifyAnalyzerAsync(source);
        }

        //a ! only quiets a nullable warning: lines!.Add and lines![0] fill the local all the same
        [TestMethod]
        public async Task AWriteThroughANullForgiving_FillsTheLocal()
        {
            var source = @"
#nullable enable
public partial class T
{
    static void Show([PatTech.Localization.Localized] System.Collections.Generic.List<string> value) { }
    static void Each([PatTech.Localization.Localized] string[] value) { }

    static void M()
    {
        var lines = new System.Collections.Generic.List<string> { Loc };
        lines!.Add(Plain);
        Show({|#0:lines|});

        var words = new[] { Loc };
        words![0] = Plain;
        Each({|#1:words|});
    }
}
" + Boilerplate;
            await VerifyCS.VerifyAnalyzerAsync(
                    source,
                    VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(0).WithArguments("value", "Show"),
                    VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic).WithLocation(1).WithArguments("value", "Each"));
        }

        [TestMethod]
        public async Task LocalHoldingNonLocalizedValue_IsFlagged()
        {
            var source = @"
public partial class T
{
    static void M()
    {
        var s = Plain;
        Test({|#0:s|}, s);
    }
}
" + Boilerplate;
            await VerifyCS.VerifyAnalyzerAsync(
                    source,
                    VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic)
                        .WithLocation(0)
                        .WithArguments("x", "Test"));
        }

        [TestMethod]
        public async Task LocalReassignedToNonLocalized_IsFlagged_Conservatively()
        {
            // Any non-localized assignment anywhere in scope makes the local suspect.
            var source = @"
public partial class T
{
    static void M()
    {
        var s = Loc;
        s = Plain;
        Test({|#0:s|}, s);
    }
}
" + Boilerplate;
            await VerifyCS.VerifyAnalyzerAsync(
                    source,
                    VerifyCS.Diagnostic(LocalizationAnalyzer.MethodParameterDiagnostic)
                        .WithLocation(0)
                        .WithArguments("x", "Test"));
        }

        [TestMethod]
        public async Task LocalReassignedToLocalized_IsNotFlagged()
        {
            var source = @"
public partial class T
{
    static void M()
    {
        var s = Loc;
        s = Loc;
        Test(s, s);
    }
}
" + Boilerplate;
            await VerifyCS.VerifyAnalyzerAsync(source);
        }

        //the IDE hands an unchanged tree to the next compilation: what was found for its locals
        //in the last one names that one's locals, and must not stand for this one's
        [TestMethod]
        public async Task AnUnchangedTree_InTheNextCompilation_IsTracedAgain()
        {
            var tree = CSharpSyntaxTree.ParseText(@"
public partial class T
{
    static void Fill([PatTech.Localization.Localized(Origin = true)] out string s) { s = Loc; }
    static void Good() { Fill(out var s); Test(s, null); }
    static void Raw() { string s = Loc; s = ""raw""; Test(s, null); }
}
" + Boilerplate);
            var first = CSharpCompilation.Create(
                "Probe",
                new[] { tree },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var next = first.AddSyntaxTrees(CSharpSyntaxTree.ParseText("class Other { }"));

            var before = await Reported(first);
            CollectionAssert.AreEqual(new List<int> { 5 }, before);
            CollectionAssert.AreEqual(before, await Reported(next));
        }

        //the lines PTL001 reports on
        private static async Task<List<int>> Reported(Compilation compilation)
        {
            var diagnostics = await compilation
                .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new LocalizationAnalyzer()))
                .GetAnalyzerDiagnosticsAsync();
            return diagnostics.Select(d => d.Location.GetLineSpan().StartLinePosition.Line).OrderBy(line => line).ToList();
        }
    }
}
