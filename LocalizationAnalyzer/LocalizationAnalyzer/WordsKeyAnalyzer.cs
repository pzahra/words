using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace LocalizationAnalyzer
{
    /// <summary>
    /// Roslyn analyzer for the rules on a key's name. PTL002: a compile-time-constant string
    /// supplied to a <c>[PatTech.Localization.WordsKey]</c> target must be a key declared in a
    /// <c>*words.ini</c>. PTL003: so must each key a value in one of those files names.
    /// </summary>
    /// <remarks>
    /// The counterpart to <see cref="LocalizationAnalyzer"/> (which validates the value
    /// side): this validates the key side. Keys are read from the <c>*words.ini</c> files
    /// made available to the compilation as AdditionalFiles; when none are present the
    /// analyzer stays silent. Only constant strings are checked — runtime expressions are
    /// left alone, but for their fixed start. Method, constructor, indexer and attribute
    /// arguments, property/field assignments and the initializers of fields, properties
    /// and parameters are covered, each as the compiler's operation for it. A member that overrides or implements a marked one counts
    /// as marked, so an <c>IWords</c> implementation need not repeat the attribute. In the
    /// files themselves, each reference (<c>{&gt;key}</c>), constant (<c>{$name}</c>) and
    /// selector (<c>{0#word}</c>) a rendered value holds is checked where it is written, under
    /// a rule of its own, so a library whose words are completed by its host's file can turn
    /// that off and keep its code checked.
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public class WordsKeyAnalyzer : DiagnosticAnalyzer
    {
        /// <summary>The diagnostic ID for PTL002 warnings.</summary>
        public const string DiagnosticId = "PTL002";
        /// <summary>The short title shown for PTL002 diagnostics.</summary>
        public const string Title = "Unknown words key";
        /// <summary>The diagnostic category under which PTL002 is grouped.</summary>
        public const string Category = "PatTech.Localization";
        /// <summary>The long-form description of what PTL002 enforces.</summary>
        public const string Description = "A string passed to a [WordsKey] target must be a key declared in a words.ini.";

        /// <summary>Fully qualified name of the attribute that marks a symbol as taking a words key.</summary>
        public static readonly string WordsKeyAttributeName = "PatTech.Localization.WordsKeyAttribute";

        /// <summary>Fires when a constant string bound to a <c>[WordsKey]</c> target is not a declared key.</summary>
        public static readonly DiagnosticDescriptor UnknownKeyDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "'{0}' is not a known words key",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);

        /// <summary>
        /// Fires when a dynamically-built key (concatenation/interpolation) has a leading literal prefix
        /// that no declared key shares — a likely typo in the constant part. The dynamic tail is not
        /// checked, so a correct prefix never warns.
        /// </summary>
        public static readonly DiagnosticDescriptor UnknownKeyPrefixDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "No words key starts with '{0}'",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);

        /// <summary>
        /// Fires when a key, or the fixed start of a built one, can't be a key's name at all: code names
        /// keys language-neutrally, so a plural form (<c>"some.key#other"</c>) is never named there — a
        /// count picks it — and no other character outside a key's grammar reaches a key either.
        /// </summary>
        public static readonly DiagnosticDescriptor InvalidKeyDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "'{0}' is not a words key name: keys are dotted segments of any script's letters and digits, '_' and '-', in NFC, and a plural form is picked by a count, never named",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);

        /// <summary>The diagnostic ID for PTL003 warnings.</summary>
        public const string ReferenceDiagnosticId = "PTL003";
        /// <summary>The short title shown for PTL003 diagnostics.</summary>
        public const string ReferenceTitle = "Words key a words.ini value cannot read";
        /// <summary>The long-form description of what PTL003 enforces.</summary>
        public const string ReferenceDescription = "A reference, a constant or a selector in a words.ini value must name a key a words.ini declares, and not the key whose words hold it.";

        /// <summary>
        /// Fires when a value in a <c>*words.ini</c> names, in a reference, a constant or a selector,
        /// a key no file declares, or in a reference a form (<c>{&gt;word#few}</c>) no language writes.
        /// <c>#one</c> is a declared key's plain value, which no file writes as a form.
        /// </summary>
        public static readonly DiagnosticDescriptor UnknownReferenceDiagnostic
            = new DiagnosticDescriptor(
                    ReferenceDiagnosticId,
                    ReferenceTitle,
                    "'{0}' is not a known words key",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: ReferenceDescription);

        /// <summary>
        /// Fires when a value in a <c>*words.ini</c> names, in a reference, a constant or a selector,
        /// what can't be a key's name. A reference may name a form (<c>{&gt;word#other}</c>), so this
        /// says nothing of forms, where <see cref="InvalidKeyDiagnostic"/> does.
        /// </summary>
        public static readonly DiagnosticDescriptor InvalidReferenceDiagnostic
            = new DiagnosticDescriptor(
                    ReferenceDiagnosticId,
                    ReferenceTitle,
                    "'{0}' is not a words key name: keys are dotted segments of any script's letters and digits, '_' and '-', in NFC",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: ReferenceDescription);

        /// <summary>
        /// Fires when a value in a <c>*words.ini</c> names, in a reference or a selector, the key
        /// whose words it is, plain or a form: no word of a key reads another of its own, and the
        /// runtime renders the circular mark there.
        /// </summary>
        public static readonly DiagnosticDescriptor SelfReferenceDiagnostic
            = new DiagnosticDescriptor(
                    ReferenceDiagnosticId,
                    ReferenceTitle,
                    "'{0}' is named in its own words",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: ReferenceDescription);

        /// <summary>The diagnostic ID of the conventions a declared key's name is held to.</summary>
        public const string ConventionDiagnosticId = "PTL004";
        /// <summary>The short title shown for PTL004 diagnostics.</summary>
        public const string ConventionTitle = "Words key name breaks a convention";
        /// <summary>The long-form description of what PTL004 holds a name to.</summary>
        public const string ConventionDescription = "A key a words.ini declares is named in lowercase, in a-z, 0-9 and '-', with one '-' between words, at most five segments deep, and unlike any other name but for its spelling.";

        /// <summary>Fires at a header that writes a segment with an uppercase letter. Off until a project turns PTL004 on.</summary>
        public static readonly DiagnosticDescriptor UppercaseKeyDiagnostic
            = new DiagnosticDescriptor(
                    ConventionDiagnosticId,
                    ConventionTitle,
                    "'{0}' has an uppercase letter; keys are compared case and all, and the convention is lowercase",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: false,
                    description: ConventionDescription);
        /// <summary>Fires at a header that writes a segment with a <c>_</c>, or a <c>-</c> that joins no two words. Off until a project turns PTL004 on.</summary>
        public static readonly DiagnosticDescriptor MisjoinedKeyDiagnostic
            = new DiagnosticDescriptor(
                    ConventionDiagnosticId,
                    ConventionTitle,
                    "'{0}' has a '_', or a '-' that joins no two words; the convention is one '-' between words",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: false,
                    description: ConventionDescription);
        /// <summary>Fires at a header that writes a segment with a character outside a-z, 0-9 and <c>-</c>. Off until a project turns PTL004 on.</summary>
        public static readonly DiagnosticDescriptor OddCharacterKeyDiagnostic
            = new DiagnosticDescriptor(
                    ConventionDiagnosticId,
                    ConventionTitle,
                    "'{0}' has a character outside a-z, 0-9 and '-'",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: false,
                    description: ConventionDescription);
        /// <summary>Fires at a header that writes a segment another key spells differently. Off until a project turns PTL004 on.</summary>
        public static readonly DiagnosticDescriptor NearDuplicateKeyDiagnostic
            = new DiagnosticDescriptor(
                    ConventionDiagnosticId,
                    ConventionTitle,
                    "'{0}' differs from '{1}' only by case or by '-' and '_'",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: false,
                    description: ConventionDescription);
        /// <summary>Fires at a header whose name is more than five segments deep. Off until a project turns PTL004 on.</summary>
        public static readonly DiagnosticDescriptor DeepKeyDiagnostic
            = new DiagnosticDescriptor(
                    ConventionDiagnosticId,
                    ConventionTitle,
                    "'{0}' has {1} segments; a name deeper than 5 probably needs restructuring",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: false,
                    description: ConventionDescription);

        /// <summary>
        /// The descriptors this analyzer can report: PTL002's for code (exact key, leading prefix and
        /// no key name), PTL003's for a words.ini (unknown key, no key name and a key named in its own words) and PTL004's for a
        /// declared key's name, which are off until a project turns them on.
        /// </summary>
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
            = ImmutableArray.Create(UnknownKeyDiagnostic, UnknownKeyPrefixDiagnostic, InvalidKeyDiagnostic, UnknownReferenceDiagnostic, InvalidReferenceDiagnostic, SelfReferenceDiagnostic,
                    UppercaseKeyDiagnostic, MisjoinedKeyDiagnostic, OddCharacterKeyDiagnostic, NearDuplicateKeyDiagnostic, DeepKeyDiagnostic);

        /// <summary>
        /// Reads the <c>*words.ini</c> AdditionalFiles once per compilation, then (only if any keys were
        /// found) registers callbacks for invocations, object creations (an attribute's among them),
        /// indexer references, assignments and initializers, and for each of the files themselves.
        /// </summary>
        /// <param name="context">The analysis context to register callbacks on.</param>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();

            context.RegisterCompilationStartAction(start =>
            {
                // a compilation keeps the keys and the forms; what a rule reports in a file it reads
                // there, in its own action, and only while the rule is on: the action runs
                // whether it is or not, since the rules share an analyzer
                var options = start.Compilation.Options;
                var references = UnknownReferenceDiagnostic.GetEffectiveSeverity(options) != ReportDiagnostic.Suppress;
                var conventions = UppercaseKeyDiagnostic.GetEffectiveSeverity(options) != ReportDiagnostic.Suppress;
                var words = WordsIniReader.Load(start.Options.AdditionalFiles, start.CancellationToken);
                var keys = words.Keys;
                if (keys.Count == 0)
                {
                    // No words.ini available to validate against — stay silent rather than warn on everything.
                    return;
                }

                // the compiler's operations rather than its syntax: an argument is bound to its
                // parameter already, a default and a params array among them, an attribute is a
                // creation with assignments, and an initializer is an operation of its own
                start.RegisterOperationAction(
                        c => AnalyzeArguments(new Reporter(c), ((IInvocationOperation)c.Operation).Arguments, keys, ((IInvocationOperation)c.Operation).Instance?.Type),
                        OperationKind.Invocation);
                start.RegisterOperationAction(
                        c => AnalyzeArguments(new Reporter(c), ((IObjectCreationOperation)c.Operation).Arguments, keys, null),
                        OperationKind.ObjectCreation);
                start.RegisterOperationAction(
                        c => AnalyzeArguments(new Reporter(c), ((IPropertyReferenceOperation)c.Operation).Arguments, keys, ((IPropertyReferenceOperation)c.Operation).Instance?.Type),
                        OperationKind.PropertyReference);
                start.RegisterOperationAction(
                        c => AnalyzeAssignment(new Reporter(c), (IAssignmentOperation)c.Operation, keys),
                        OperationKind.SimpleAssignment,
                        OperationKind.CoalesceAssignment);
                start.RegisterOperationAction(
                        c => AnalyzeInitializer(c, keys),
                        OperationKind.FieldInitializer,
                        OperationKind.PropertyInitializer,
                        OperationKind.ParameterInitializer);
                // a local function's and a lambda's own attributes and defaults, which no
                // operation action is handed
                start.RegisterSyntaxNodeAction(c => AnalyzeSignature(c, keys), LocalSignature.Kinds);
                if (references)
                {
                    start.RegisterAdditionalFileAction(c => AnalyzeIni(c, words));
                }
                if (conventions)
                {
                    var siblings = WordsKeyConventions.Siblings(keys);
                    start.RegisterAdditionalFileAction(c => AnalyzeNames(c, siblings));
                }
            });
        }

        /// <summary>
        /// PTL003, a <c>*words.ini</c>'s own keys: each reference, constant and selector in a value a runtime
        /// renders, resolved as the runtime resolves it (<c>{&gt;.sub}</c> against the key whose words
        /// hold it) and reported where the file writes it.
        /// </summary>
        private static void AnalyzeIni(AdditionalFileAnalysisContext context, WordsIniSet words)
        {
            var source = WordsIniReader.IsWordsFile(context.AdditionalFile.Path)
                ? context.AdditionalFile.GetText(context.CancellationToken)
                : null;
            if (source is null)
            {
                return;
            }

            // the file's values, with each character's place: read here and let go when the action ends
            var values = WordsIniReader.Read(source.ToString(), null, null, cancellationToken: context.CancellationToken);
            foreach (var value in values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                foreach (var reference in WordsIniTemplate.References(value.Text))
                {
                    var target = reference.Kind == WordsIniReferenceKind.Constant ? reference.Key : Relative(reference.Key, value.Key);
                    var problem = ProblemWith(words, reference.Kind, target);
                    // a key its own words name, with a form or without: the runtime's circular cut
                    if (problem == null && reference.Kind != WordsIniReferenceKind.Constant && KeyOf(target) == value.Key)
                    {
                        problem = SelfReferenceDiagnostic;
                        target = value.Key;
                    }
                    if (problem != null)
                    {
                        var span = value.SpanOf(reference.Start, reference.Length);
                        var location = Location.Create(context.AdditionalFile.Path, span, source.Lines.GetLinePositionSpan(span));
                        context.ReportDiagnostic(Diagnostic.Create(problem, location, target));
                    }
                }
            }
        }

        /// <summary>
        /// PTL004, a declared key's name: each convention the file keeps, reported at the header
        /// that writes the segment that breaks it. A section of an <c>.editorconfig</c> that
        /// matches the file may say which conventions those are.
        /// </summary>
        private static void AnalyzeNames(AdditionalFileAnalysisContext context, Dictionary<string, SortedSet<string>> siblings)
        {
            var source = WordsIniReader.IsWordsFile(context.AdditionalFile.Path)
                ? context.AdditionalFile.GetText(context.CancellationToken)
                : null;
            if (source is null)
            {
                return;
            }
            context.Options.AnalyzerConfigOptionsProvider.GetOptions(context.AdditionalFile)
                .TryGetValue(WordsKeyConventions.OptionName, out var chosen);
            var conventions = WordsKeyConventions.Parse(chosen);
            if (conventions.Count == 0)
            {
                return;
            }

            var headers = new List<WordsIniHeader>();
            WordsIniReader.Read(source.ToString(), null, null, headers, withValues: false, cancellationToken: context.CancellationToken);
            foreach (var problem in WordsKeyConventions.Problems(headers, siblings, conventions))
            {
                var span = problem.Header.Name;
                var location = Location.Create(context.AdditionalFile.Path, span, source.Lines.GetLinePositionSpan(span));
                var key = problem.Header.Key;
                switch (problem.Convention)
                {
                    case WordsKeyConvention.Lowercase:
                        context.ReportDiagnostic(Diagnostic.Create(UppercaseKeyDiagnostic, location, key));
                        break;
                    case WordsKeyConvention.Hyphens:
                        context.ReportDiagnostic(Diagnostic.Create(MisjoinedKeyDiagnostic, location, key));
                        break;
                    case WordsKeyConvention.Plain:
                        context.ReportDiagnostic(Diagnostic.Create(OddCharacterKeyDiagnostic, location, key));
                        break;
                    case WordsKeyConvention.NearDuplicates:
                        context.ReportDiagnostic(Diagnostic.Create(NearDuplicateKeyDiagnostic, location, problem.Own, problem.Other));
                        break;
                    case WordsKeyConvention.Depth:
                        context.ReportDiagnostic(Diagnostic.Create(DeepKeyDiagnostic, location, key, problem.Segments));
                        break;
                }
            }
        }

        /// <summary><c>.sub</c> under <paramref name="baseKey"/>, as the runtime resolves a relative key.</summary>
        private static string Relative(string key, string baseKey)
            => !key.StartsWith(".", StringComparison.Ordinal) ? key : baseKey.Length == 0 ? key.Substring(1) : baseKey + key;

        /// <summary>The key <paramref name="target"/> names, its form aside: <c>word</c> of <c>word#other</c>.</summary>
        private static string KeyOf(string target)
        {
            var mark = target.IndexOf('#');
            return mark > 0 ? target.Substring(0, mark) : target;
        }

        /// <summary>
        /// What is wrong with a key a value names, if anything. A selector picks among a key's forms,
        /// so it names a key; a reference or a constant reads a key's plain value or one form of it
        /// by name (<c>word#other</c>, in any case), which some language has to write, or the
        /// reference only ever reads what the form falls back to. <c>#one</c> is the plain value.
        /// A constant has no forms, so one named with a form is an entry nothing writes.
        /// </summary>
        private static DiagnosticDescriptor ProblemWith(WordsIniSet words, WordsIniReferenceKind kind, string target)
        {
            var mark = kind == WordsIniReferenceKind.Selector ? -1 : target.IndexOf('#');
            if (mark > 0)
            {
                var key = target.Substring(0, mark);
                var form = target.Substring(mark).ToLowerInvariant();
                return !WordsIniKeys.IsKeyName(key) ? InvalidReferenceDiagnostic
                    : key.StartsWith("$", StringComparison.Ordinal) ? UnknownReferenceDiagnostic
                    : !(form == "#one" ? words.Keys.Contains(key) : words.Forms.Contains(key + form)) ? UnknownReferenceDiagnostic
                    : null;
            }
            return !WordsIniKeys.IsKeyName(target) ? InvalidReferenceDiagnostic
                : !words.Keys.Contains(target) ? UnknownReferenceDiagnostic
                : null;
        }

        /// <summary>
        /// A call's, a creation's or an indexer's arguments, each bound to its parameter by the
        /// compiler: by name, by position, or gathered into a <c>params</c> one. An argument left
        /// out reads its parameter's default, which is checked where it is written when this
        /// compilation writes it (<see cref="AnalyzeInitializer"/>), and here, on the call, when
        /// another assembly does.
        /// </summary>
        private static void AnalyzeArguments(
                Reporter reporter,
                ImmutableArray<IArgumentOperation> arguments,
                ImmutableHashSet<string> keys,
                ITypeSymbol receiver)
        {
            foreach (var argument in arguments)
            {
                var parameter = argument.Parameter;
                if (parameter is null || !HasWordsKeyAttribute(parameter, receiver))
                {
                    continue;
                }
                if (argument.ArgumentKind == ArgumentKind.DefaultValue
                        && SymbolEqualityComparer.Default.Equals(parameter.ContainingAssembly, reporter.Compilation.Assembly))
                {
                    continue;
                }
                CheckValue(reporter, argument.Value, keys, IsKeyPrefix(parameter, receiver));
            }
        }

        /// <summary>
        /// A simple or <c>??=</c> assignment to a marked property or field: in a statement, in an
        /// object initializer or a <c>with</c>, and an attribute's <c>Name = "key"</c>.
        /// </summary>
        private static void AnalyzeAssignment(Reporter reporter, IAssignmentOperation assignment, ImmutableHashSet<string> keys)
        {
            ISymbol target;
            ITypeSymbol receiver;
            switch (assignment.Target)
            {
                case IPropertyReferenceOperation property:
                    target = property.Property;
                    receiver = property.Instance?.Type;
                    break;
                case IFieldReferenceOperation field:
                    target = field.Field;
                    receiver = null;
                    break;
                default:
                    return;
            }

            if (HasWordsKeyAttribute(target, receiver))
            {
                CheckValue(reporter, assignment.Value, keys, IsKeyPrefix(target, receiver));
            }
        }

        /// <summary>
        /// What a marked field, property or parameter is declared with:
        /// <c>[WordsKey] string Key = "key";</c>, and a parameter's default.
        /// </summary>
        private static void AnalyzeInitializer(OperationAnalysisContext context, ImmutableHashSet<string> keys)
        {
            var marked = false;
            var prefix = false;
            IOperation value;
            switch (context.Operation)
            {
                case IFieldInitializerOperation fields:
                    value = fields.Value;
                    foreach (var field in fields.InitializedFields)
                    {
                        marked |= HasWordsKeyAttribute(field);
                        prefix |= IsKeyPrefix(field);
                    }
                    break;
                case IPropertyInitializerOperation properties:
                    value = properties.Value;
                    foreach (var property in properties.InitializedProperties)
                    {
                        marked |= HasWordsKeyAttribute(property);
                        prefix |= IsKeyPrefix(property);
                    }
                    break;
                case IParameterInitializerOperation parameter:
                    value = parameter.Value;
                    marked = HasWordsKeyAttribute(parameter.Parameter);
                    prefix = IsKeyPrefix(parameter.Parameter);
                    break;
                default:
                    return;
            }

            if (marked)
            {
                CheckValue(new Reporter(context), value, keys, prefix);
            }
        }

        /// <summary>
        /// A local function's or a lambda's own attributes, its parameters' attributes and its
        /// marked parameters' defaults, each checked as a member's are.
        /// </summary>
        private static void AnalyzeSignature(SyntaxNodeAnalysisContext context, ImmutableHashSet<string> keys)
        {
            var reporter = new Reporter(context);
            foreach (var attribute in LocalSignature.Attributes(context.Node))
            {
                var applied = context.SemanticModel.GetOperation(attribute, context.CancellationToken);
                if (applied is null)
                {
                    continue;
                }
                foreach (var operation in applied.DescendantsAndSelf())
                {
                    switch (operation)
                    {
                        case IObjectCreationOperation creation:
                            AnalyzeArguments(reporter, creation.Arguments, keys, null);
                            break;
                        case ISimpleAssignmentOperation assignment:
                            AnalyzeAssignment(reporter, assignment, keys);
                            break;
                    }
                }
            }

            foreach (var parameter in LocalSignature.Parameters(context.Node))
            {
                if (parameter.Default is null
                        || !(context.SemanticModel.GetDeclaredSymbol(parameter, context.CancellationToken) is IParameterSymbol symbol)
                        || !HasWordsKeyAttribute(symbol))
                {
                    continue;
                }
                // the compiler has no operation for a parenthesized default as such
                var written = parameter.Default.Value;
                while (written is ParenthesizedExpressionSyntax parenthesized)
                {
                    written = parenthesized.Expression;
                }
                var value = context.SemanticModel.GetOperation(written, context.CancellationToken);
                if (value != null)
                {
                    CheckValue(reporter, value, keys, IsKeyPrefix(symbol));
                }
            }
        }

        /// <summary>
        /// Validates the value bound to a <c>[WordsKey]</c> target. An array's or a collection
        /// expression's elements are each a key, as a <c>params</c> parameter gathers them or as
        /// written out. A compile-time-constant string is checked exactly. A dynamically-built string
        /// (concatenation/interpolation) can't be resolved, so it is only flagged when a determinable
        /// leading literal prefix matches no declared key.
        /// </summary>
        private static void CheckValue(Reporter reporter, IOperation value, ImmutableHashSet<string> keys, bool asBase = false)
        {
            value = Unconverted(value);
            switch (value)
            {
                // an arm of a ?: or a switch and a side of a ?? are each a key, as written:
                // the one the compiler would fold away among them
                case IConditionalOperation conditional when conditional.WhenFalse != null:
                    CheckValue(reporter, conditional.WhenTrue, keys, asBase);
                    CheckValue(reporter, conditional.WhenFalse, keys, asBase);
                    return;
                case ICoalesceOperation coalesce:
                    CheckValue(reporter, coalesce.Value, keys, asBase);
                    CheckValue(reporter, coalesce.WhenNull, keys, asBase);
                    return;
                case ISwitchExpressionOperation choice:
                    foreach (var arm in choice.Arms)
                    {
                        CheckValue(reporter, arm.Value, keys, asBase);
                    }
                    return;
                case IArrayCreationOperation array when array.Initializer != null:
                    CheckElements(reporter, array.Initializer.ElementValues, keys, asBase);
                    return;
                case IArrayInitializerOperation initializer:
                    CheckElements(reporter, initializer.ElementValues, keys, asBase);
                    return;
                case ICollectionExpressionOperation collection:
                    CheckElements(reporter, collection.Elements, keys, asBase);
                    return;
                case ISpreadOperation _:
                    // a spread brings in a collection made elsewhere
                    return;
            }

            var constant = value.ConstantValue;
            if (constant.HasValue && constant.Value is string key)
            {
                // "" names no key on purpose: an inline or markup extension takes it to mean nothing
                if (key.Length == 0)
                {
                    return;
                }
                // a base: itself a key, or what some key lies under; a dot after it is the
                // same base, the one its relatives are joined to
                if (asBase)
                {
                    if (key.Length > 1 && key[key.Length - 1] == '.')
                    {
                        key = key.Substring(0, key.Length - 1);
                    }
                    if (!WordsIniKeys.IsKeyName(key))
                    {
                        reporter.Report(Diagnostic.Create(InvalidKeyDiagnostic, PlaceOf(value), key));
                    }
                    else if (!keys.Contains(key) && !AnyKeyStartsWith(keys, key + "."))
                    {
                        reporter.Report(Diagnostic.Create(UnknownKeyPrefixDiagnostic, PlaceOf(value), key + "."));
                    }
                    return;
                }
                if (!WordsIniKeys.IsKeyName(key))
                {
                    reporter.Report(Diagnostic.Create(InvalidKeyDiagnostic, PlaceOf(value), key));
                }
                else if (!keys.Contains(key))
                {
                    reporter.Report(Diagnostic.Create(UnknownKeyDiagnostic, PlaceOf(value), key));
                }
                return;
            }

            // Not constant: built at runtime. Don't flag the value itself (we can't know it), but if there
            // is a fixed leading segment that no key name can start with, or that matches no key at all,
            // that prefix is probably wrong.
            var prefix = LeadingLiteralPrefix(value);
            if (prefix.Length > 0 && !WordsIniKeys.CouldStartKeyName(prefix))
            {
                reporter.Report(Diagnostic.Create(InvalidKeyDiagnostic, PlaceOf(value), prefix));
            }
            else if (prefix.Length > 0 && !AnyKeyStartsWith(keys, prefix))
            {
                reporter.Report(Diagnostic.Create(UnknownKeyPrefixDiagnostic, PlaceOf(value), prefix));
            }
        }

        private static void CheckElements(Reporter reporter, ImmutableArray<IOperation> elements, ImmutableHashSet<string> keys, bool asBase = false)
        {
            foreach (var element in elements)
            {
                CheckValue(reporter, element, keys, asBase);
            }
        }

        /// <summary>
        /// The whole expression a value is written as: the parentheses around it are no
        /// operation of the compiler's, and the report covers them as it covers the rest.
        /// </summary>
        private static Location PlaceOf(IOperation value)
        {
            // a default another assembly wrote is reported on the call, as it stands
            if (value.IsImplicit)
            {
                return value.Syntax.GetLocation();
            }
            var written = value.Syntax;
            while (written.Parent is ParenthesizedExpressionSyntax parenthesized)
            {
                written = parenthesized;
            }
            return written.GetLocation();
        }

        /// <summary>
        /// The value under the conversions the compiler put around it, as a string handed to an
        /// <c>object</c> has one. Anything else handed to an <c>object</c> is that object, no key
        /// and no array of keys, and is left under its conversion.
        /// </summary>
        private static IOperation Unconverted(IOperation value)
        {
            while (true)
            {
                switch (value)
                {
                    // a ?: , a ?? or a switch under a conversion, a cast among them, is its arms,
                    // each of which is unwrapped in its turn
                    case IConversionOperation chosen
                            when chosen.Operand is IConditionalOperation
                            || chosen.Operand is ICoalesceOperation
                            || chosen.Operand is ISwitchExpressionOperation:
                        value = chosen.Operand;
                        continue;
                    case IConversionOperation boxed when boxed.IsImplicit
                            && boxed.Type?.SpecialType == SpecialType.System_Object
                            && boxed.Operand.Type?.SpecialType != SpecialType.System_String:
                        return value;
                    case IConversionOperation conversion when conversion.IsImplicit:
                        value = conversion.Operand;
                        continue;
                    case IParenthesizedOperation parenthesized:
                        value = parenthesized.Operand;
                        continue;
                    default:
                        return value;
                }
            }
        }

        /// <summary>
        /// The fixed text at the start of a dynamically-built string, or "" if none can be determined.
        /// Handles a string concatenation whose left side is constant and a leading run of interpolated
        /// string text; anything more involved yields "" (skipped) to keep the heuristic simple.
        /// </summary>
        private static string LeadingLiteralPrefix(IOperation value)
        {
            value = Unconverted(value);
            var constant = value.ConstantValue;
            if (constant.HasValue)
            {
                return constant.Value as string ?? string.Empty;
            }

            switch (value)
            {
                // a + of one's own makes what it likes of its operands
                case IBinaryOperation binary when binary.OperatorKind == BinaryOperatorKind.Add
                        && (binary.OperatorMethod is null || binary.OperatorMethod.ContainingType?.SpecialType == SpecialType.System_String):
                    {
                        var left = Unconverted(binary.LeftOperand).ConstantValue;
                        if (left.HasValue && left.Value is string leftText)
                        {
                            // Whole left side is constant — keep folding into the right.
                            return leftText + LeadingLiteralPrefix(binary.RightOperand);
                        }
                        return LeadingLiteralPrefix(binary.LeftOperand);
                    }

                case IInterpolatedStringOperation interpolated:
                    {
                        var builder = new StringBuilder();
                        foreach (var part in interpolated.Parts)
                        {
                            if (part is IInterpolatedStringTextOperation text && text.Text.ConstantValue.Value is string written)
                            {
                                builder.Append(written);
                            }
                            else
                            {
                                break; // stop at the first {hole}
                            }
                        }
                        return builder.ToString();
                    }

                default:
                    return string.Empty;
            }
        }

        // a compilation's keys in ordinal order, sorted when the first built key asks
        private static readonly ConditionalWeakTable<ImmutableHashSet<string>, string[]> SortedKeys
            = new ConditionalWeakTable<ImmutableHashSet<string>, string[]>();
        private static readonly ConditionalWeakTable<ImmutableHashSet<string>, string[]>.CreateValueCallback SortKeys = keys =>
        {
            var sorted = new string[keys.Count];
            var next = 0;
            foreach (var key in keys)
            {
                sorted[next++] = key;
            }
            Array.Sort(sorted, StringComparer.Ordinal);
            return sorted;
        };

        /// <summary>
        /// Whether any key starts with <paramref name="prefix"/>. In ordinal order the keys that
        /// do stand together, from the first key that is not before the prefix: so that one
        /// starts with it, or none does.
        /// </summary>
        internal static bool AnyKeyStartsWith(ImmutableHashSet<string> keys, string prefix)
        {
            var sorted = SortedKeys.GetValue(keys, SortKeys);
            int low = 0, high = sorted.Length;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (string.CompareOrdinal(sorted[middle], prefix) < 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            return low < sorted.Length && sorted[low].StartsWith(prefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// A member's answer to "is it marked", found once: with no receiver, and for each type
        /// it is asked on behalf of, since a member may implement a marked interface's for a
        /// type that inherits it.
        /// </summary>
        private sealed class MarkAnswers
        {
            /// <summary>0 while not found, 1 marked, 2 not.</summary>
            public int Own;
            // held weakly as the member is: a member from a referenced assembly outlives the
            // compilation, and a receiver from source must not keep that one alive
            public ConditionalWeakTable<ITypeSymbol, object> ByReceiver;
        }

        // The table holds its symbols weakly and their answers beside them, so it keeps no
        // compilation alive, which is what RS1008 guards against
#pragma warning disable RS1008
        private static readonly ConditionalWeakTable<ISymbol, MarkAnswers> KeyMarks = new ConditionalWeakTable<ISymbol, MarkAnswers>();
#pragma warning restore RS1008

        /// <summary>
        /// Whether <paramref name="symbol"/> (a parameter, property or field) is marked <c>[WordsKey]</c>,
        /// itself or through a member it overrides or implements, at any remove: the key parameter of a
        /// class's indexer that implements <c>IWords</c>' is marked as that one is.
        /// </summary>
        private static bool HasWordsKeyAttribute(ISymbol symbol, ITypeSymbol receiver = null)
        {
            INamedTypeSymbol declaring;
            switch (symbol)
            {
                case IParameterSymbol parameter:
                    declaring = parameter.ContainingSymbol?.ContainingType;
                    break;
                case IPropertySymbol property:
                    declaring = property.ContainingType;
                    break;
                default:
                    // a field is marked by its own attribute only
                    return HasOwnWordsKeyAttribute(symbol);
            }

            // List<string>.Add is List<T>.Add to its marks, and one entry in the table
            var answers = KeyMarks.GetOrCreateValue(symbol.OriginalDefinition);
            // the receiver adds to the answer only where it is another type than the member's own
            if (!(receiver is INamedTypeSymbol asked) || SymbolEqualityComparer.Default.Equals(asked, declaring))
            {
                var known = Volatile.Read(ref answers.Own);
                if (known == 0)
                {
                    known = FindWordsKeyAttribute(symbol, null) ? 1 : 2;
                    Volatile.Write(ref answers.Own, known);
                }
                return known == 1;
            }

            var byReceiver = LazyInitializer.EnsureInitialized(
                ref answers.ByReceiver,
                () => new ConditionalWeakTable<ITypeSymbol, object>());
            return (bool)byReceiver.GetValue(asked, _ => FindWordsKeyAttribute(symbol, receiver));
        }

        /// <summary>The walk <see cref="HasWordsKeyAttribute"/> keeps the answer of.</summary>
        private static bool FindWordsKeyAttribute(ISymbol symbol, ITypeSymbol receiver)
        {
            if (HasOwnWordsKeyAttribute(symbol))
            {
                return true;
            }

            switch (symbol)
            {
                case IParameterSymbol parameter:
                    foreach (var member in BaseMembers(parameter.ContainingSymbol, receiver))
                    {
                        var parameters = member is IMethodSymbol method
                            ? method.Parameters
                            : ((IPropertySymbol)member).Parameters;
                        if (parameter.Ordinal < parameters.Length && HasWordsKeyAttribute(parameters[parameter.Ordinal], receiver))
                        {
                            return true;
                        }
                    }
                    return false;

                case IPropertySymbol property:
                    foreach (var member in BaseMembers(property, receiver))
                    {
                        if (HasWordsKeyAttribute(member, receiver))
                        {
                            return true;
                        }
                    }
                    return false;

                default:
                    return false;
            }
        }

        /// <summary>
        /// The method or property <paramref name="member"/> overrides, and the interface members it
        /// implements, explicitly or implicitly, for its own type or for <paramref name="receiver"/>,
        /// which may implement an interface through it by inheritance; nothing for any other symbol.
        /// </summary>
        internal static IEnumerable<ISymbol> BaseMembers(ISymbol member, ITypeSymbol receiver)
        {
            // a generic method called as Generic<int> implements as its definition, Generic<T>
            if (member is IMethodSymbol generic && !SymbolEqualityComparer.Default.Equals(generic, generic.ConstructedFrom))
            {
                member = generic.ConstructedFrom;
            }

            ImmutableArray<ISymbol> explicitImplementations;
            ISymbol overridden;
            switch (member)
            {
                case IMethodSymbol method:
                    explicitImplementations = ImmutableArray<ISymbol>.CastUp(method.ExplicitInterfaceImplementations);
                    overridden = method.OverriddenMethod;
                    break;
                case IPropertySymbol property:
                    explicitImplementations = ImmutableArray<ISymbol>.CastUp(property.ExplicitInterfaceImplementations);
                    overridden = property.OverriddenProperty;
                    break;
                default:
                    yield break;
            }

            if (overridden != null)
            {
                yield return overridden;
            }

            foreach (var implemented in explicitImplementations)
            {
                yield return implemented;
            }

            var type = member.ContainingType;
            // only a public member of a class or struct implements an interface's implicitly
            if (!explicitImplementations.IsEmpty
                    || member.DeclaredAccessibility != Accessibility.Public
                    || type is null
                    || type.TypeKind == TypeKind.Interface)
            {
                yield break;
            }
            var implementers = receiver is INamedTypeSymbol named && !SymbolEqualityComparer.Default.Equals(named, type)
                ? new[] { type, named }
                : new[] { type };
            foreach (var implementer in implementers)
            {
                foreach (var @interface in implementer.AllInterfaces)
                {
                    foreach (var candidate in @interface.GetMembers(member.Name))
                    {
                        if (SymbolEqualityComparer.Default.Equals(implementer.FindImplementationForInterfaceMember(candidate), member))
                        {
                            yield return candidate;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Whether a marked target takes a key's start, <c>[WordsKey(Prefix = true)]</c>: by the
        /// mark it carries, or a record's other half carries, or, where neither carries one, by
        /// that of the member it overrides or implements, for its own type or for
        /// <paramref name="receiver"/>, as <see cref="HasWordsKeyAttribute"/> finds the mark.
        /// </summary>
        private static bool IsKeyPrefix(ISymbol symbol, ITypeSymbol receiver = null)
        {
            var own = OwnKeyPrefix(symbol);
            if (own.HasValue)
            {
                return own.Value;
            }

            switch (symbol)
            {
                case IParameterSymbol parameter:
                    foreach (var member in BaseMembers(parameter.ContainingSymbol, receiver))
                    {
                        var parameters = member is IMethodSymbol method
                            ? method.Parameters
                            : ((IPropertySymbol)member).Parameters;
                        if (parameter.Ordinal < parameters.Length && IsKeyPrefix(parameters[parameter.Ordinal], receiver))
                        {
                            return true;
                        }
                    }
                    return false;
                case IPropertySymbol property:
                    foreach (var member in BaseMembers(property, receiver))
                    {
                        if (IsKeyPrefix(member, receiver))
                        {
                            return true;
                        }
                    }
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The <c>Prefix</c> of the mark <paramref name="symbol"/> or its record's other half
        /// carries; none where neither carries a mark.
        /// </summary>
        private static bool? OwnKeyPrefix(ISymbol symbol)
        {
            var prefix = CarriedKeyPrefix(symbol);
            if (prefix.HasValue)
            {
                return prefix;
            }
            foreach (var same in RecordMarks.Group(symbol))
            {
                prefix = CarriedKeyPrefix(same);
                if (prefix.HasValue)
                {
                    return prefix;
                }
            }
            return null;
        }

        private static bool? CarriedKeyPrefix(ISymbol symbol)
        {
            foreach (var attribute in symbol.GetAttributes())
            {
                var attributeClass = attribute.AttributeClass;
                if (attributeClass is null
                        || attributeClass.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) != WordsKeyAttributeName)
                {
                    continue;
                }
                foreach (var named in attribute.NamedArguments)
                {
                    if (named.Key == "Prefix"
                            && named.Value.Kind != TypedConstantKind.Array
                            && named.Value.Value is bool prefix
                            && prefix)
                    {
                        return true;
                    }
                }
                return false;
            }
            return null;
        }

        private static bool HasOwnWordsKeyAttribute(ISymbol symbol)
        {
            if (CarriesWordsKeyAttribute(symbol))
            {
                return true;
            }
            foreach (var same in RecordMarks.Group(symbol))
            {
                if (CarriesWordsKeyAttribute(same))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool CarriesWordsKeyAttribute(ISymbol symbol)
        {
            foreach (var attribute in symbol.GetAttributes())
            {
                var attributeClass = attribute.AttributeClass;
                if (attributeClass != null
                        && attributeClass.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) == WordsKeyAttributeName)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
