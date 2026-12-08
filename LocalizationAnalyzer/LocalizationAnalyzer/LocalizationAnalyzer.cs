using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace LocalizationAnalyzer
{
    /// <summary>
    /// Roslyn analyzer for rule PTL001: targets marked with
    /// <c>[PatTech.Localization.Localized]</c> must receive localized values.
    /// </summary>
    /// <remarks>
    /// The analyzer inspects what a target carrying the <c>[Localized]</c> attribute
    /// is handed: the arguments of a call, a creation, an indexer and an attribute,
    /// assignments, the initializers of fields, properties and parameters, and what
    /// a method marked <c>[return: Localized]</c> returns. It warns when the
    /// expression is not itself localized — that is, when it does not read from
    /// another <c>[Localized]</c> member or call a method marked
    /// <c>[return: Localized]</c>. Expressions are examined through parentheses,
    /// <c>await</c>, conditional (<c>?:</c>) expressions, <c>switch</c> expressions and
    /// the elements of an array, so only the offending branches are flagged.
    /// </remarks>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public class LocalizationAnalyzer : DiagnosticAnalyzer
    {
        /// <summary>The diagnostic ID shared by all PTL001 warnings.</summary>
        public const string DiagnosticId = "PTL001";
        /// <summary>The short title shown for PTL001 diagnostics.</summary>
        public const string Title = "Expecting localized value";
        /// <summary>The diagnostic category under which PTL001 is grouped.</summary>
        public const string Category = "PatTech.Localization";
        /// <summary>The long-form description of what PTL001 enforces.</summary>
        public const string Description = "Localized items should receive localized strings.";

        /// <summary>
        /// Fully qualified name of the attribute that marks a symbol as expecting
        /// (or, on a method return, producing) localized text.
        /// </summary>
        public static readonly string LocalizationAttributeName = "PatTech.Localization.LocalizedAttribute";

        /// <summary>
        /// Fires when a non-localized expression is passed as an argument for a
        /// <c>[Localized]</c> method parameter (or assigned through a
        /// <c>[Localized]</c> <c>ref</c>/<c>out</c> parameter).
        /// </summary>
        public static readonly DiagnosticDescriptor MethodParameterDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "Parameter `{0}` in method `{1}` expects a localized value",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);
        /// <summary>
        /// Fires when a non-localized expression is assigned to a property
        /// marked with <c>[Localized]</c>.
        /// </summary>
        public static readonly DiagnosticDescriptor PropertyAssignmentDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "Property `{0}` expects a localized value",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);
        /// <summary>
        /// Fires when a non-localized expression is assigned to a field
        /// marked with <c>[Localized]</c>.
        /// </summary>
        public static readonly DiagnosticDescriptor FieldAssignmentDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "Field `{0}` expects a localized value",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);

        /// <summary>
        /// Fires when a non-localized expression is passed as an argument for a
        /// <c>[Localized]</c> parameter of a constructor, an attribute's among them.
        /// </summary>
        public static readonly DiagnosticDescriptor ConstructorParameterDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "Parameter `{0}` of `{1}`'s constructor expects a localized value",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);
        /// <summary>
        /// Fires when a non-localized expression is passed as an argument for a
        /// <c>[Localized]</c> parameter of an indexer.
        /// </summary>
        public static readonly DiagnosticDescriptor IndexerParameterDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "Parameter `{0}` of `{1}`'s indexer expects a localized value",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);
        /// <summary>
        /// Fires when a method marked <c>[return: Localized]</c> returns a
        /// non-localized expression.
        /// </summary>
        public static readonly DiagnosticDescriptor ReturnDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "The return of method `{0}` expects a localized value, or a mark that says `Origin = true`",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);
        /// <summary>
        /// Fires when the getter of a property marked <c>[Localized]</c>, and not
        /// <c>Origin = true</c>, returns a non-localized expression.
        /// </summary>
        public static readonly DiagnosticDescriptor GetterDiagnostic
            = new DiagnosticDescriptor(
                    DiagnosticId,
                    Title,
                    "The getter of property `{0}` expects a localized value, or a mark that says `Origin = true`",
                    Category,
                    DiagnosticSeverity.Warning,
                    isEnabledByDefault: true,
                    description: Description);

        /// <summary>
        /// The PTL001 descriptors this analyzer can report: a method's, a
        /// constructor's and an indexer's parameter, a property's and a field's
        /// assignment, and a method's return.
        /// </summary>
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
            = ImmutableArray.Create(
                    MethodParameterDiagnostic,
                    PropertyAssignmentDiagnostic,
                    FieldAssignmentDiagnostic,
                    ConstructorParameterDiagnostic,
                    IndexerParameterDiagnostic,
                    ReturnDiagnostic,
                    GetterDiagnostic);

        /// <summary>
        /// Registers the callbacks that drive the analysis, on the compiler's
        /// operations, where each argument is bound to its parameter already: the
        /// arguments of invocations, creations (an attribute's among them) and
        /// indexers, simple and <c>+=</c> assignments, initializers, and returns.
        /// Generated code is skipped and concurrent execution is enabled.
        /// </summary>
        /// <param name="context">The analysis context to register callbacks on.</param>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();

            context.RegisterOperationAction(
                    c => AnalyzeArguments(new Reporter(c), ((IInvocationOperation)c.Operation).Arguments),
                    OperationKind.Invocation);
            context.RegisterOperationAction(
                    c => AnalyzeArguments(new Reporter(c), ((IObjectCreationOperation)c.Operation).Arguments),
                    OperationKind.ObjectCreation);
            context.RegisterOperationAction(
                    c => AnalyzeArguments(new Reporter(c), ((IPropertyReferenceOperation)c.Operation).Arguments),
                    OperationKind.PropertyReference);
            context.RegisterOperationAction(
                    c => AnalyzeAssignment(new Reporter(c), c.Operation),
                    OperationKind.SimpleAssignment,
                    OperationKind.CompoundAssignment,
                    OperationKind.CoalesceAssignment);
            context.RegisterOperationAction(
                    AnalyzeInitializer,
                    OperationKind.FieldInitializer,
                    OperationKind.PropertyInitializer,
                    OperationKind.ParameterInitializer);
            context.RegisterOperationAction(AnalyzeReturn, OperationKind.Return, OperationKind.YieldReturn);
            // a local function's and a lambda's own attributes and defaults, which no operation
            // action is handed
            context.RegisterSyntaxNodeAction(AnalyzeSignature, LocalSignature.Kinds);
        }

        /// <summary>
        /// A call's, a creation's or an indexer's arguments, each bound to its parameter by
        /// the compiler. An <c>out</c> parameter receives rather than gives, and an argument
        /// left out reads a default its declaration answers for (<see cref="AnalyzeInitializer"/>).
        /// </summary>
        private static void AnalyzeArguments(Reporter reporter, ImmutableArray<IArgumentOperation> arguments)
        {
            foreach (var argument in arguments)
            {
                var parameter = argument.Parameter;
                if (parameter is null)
                {
                    continue;
                }
                // a method's own plainly marked out or ref, handed on, is filled by whoever takes
                // it: an unmarked taker fills it with text nobody vouches for
                if ((parameter.RefKind == RefKind.Out || parameter.RefKind == RefKind.Ref)
                        && argument.Value is IParameterReferenceOperation handed
                        && (handed.Parameter.RefKind == RefKind.Out || handed.Parameter.RefKind == RefKind.Ref)
                        && HeldAsPlain(handed.Parameter)
                        && MarkOf(parameter) == Mark.None)
                {
                    reporter.Report(DiagnosticFor(handed.Parameter, argument.Value.Syntax));
                    continue;
                }
                if (parameter.RefKind is RefKind.Out
                        || argument.ArgumentKind == ArgumentKind.DefaultValue
                        || !SymbolIsLocalized(parameter))
                {
                    continue;
                }
                Report(reporter, argument.Value, node => DiagnosticFor(parameter, node));
            }
        }

        /// <summary>Whether a parameter's mark is checked: any mark but an <c>out</c>'s <c>Origin</c>, which alone it speaks for.</summary>
        private static bool HeldAsPlain(IParameterSymbol parameter)
        {
            var mark = MarkOf(parameter);
            return mark == Mark.Plain || mark == Mark.Origin && parameter.RefKind != RefKind.Out;
        }

        /// <summary>
        /// A simple, <c>+=</c> or <c>??=</c> assignment to a marked property or field, in a
        /// statement, an object initializer, a <c>with</c> or an attribute's <c>Name = value</c>,
        /// and, inside a method, to its own marked parameter. An element of a marked
        /// array is one of its texts, so an assignment to it is one to the array's member.
        /// </summary>
        private static void AnalyzeAssignment(Reporter reporter, IOperation operation)
        {
            IOperation target;
            IOperation value;
            switch (operation)
            {
                case ISimpleAssignmentOperation simple:
                    target = simple.Target;
                    value = simple.Value;
                    break;
                case ICompoundAssignmentOperation compound when compound.OperatorKind == BinaryOperatorKind.Add:
                    target = compound.Target;
                    value = compound.Value;
                    break;
                case ICoalesceAssignmentOperation coalesce:
                    target = coalesce.Target;
                    value = coalesce.Value;
                    break;
                default:
                    return;
            }

            if (target is IArrayElementReferenceOperation element)
            {
                target = element.ArrayReference;
            }

            ISymbol symbol;
            switch (target)
            {
                // `field` in an accessor is the property's own text
                case IFieldReferenceOperation backing
                        when backing.Field.AssociatedSymbol is IPropertySymbol owner && MarkOf(backing.Field) == Mark.None:
                    symbol = owner;
                    break;
                case IFieldReferenceOperation field:
                    symbol = field.Field;
                    break;
                case IPropertyReferenceOperation property:
                    symbol = property.Property;
                    break;
                case IParameterReferenceOperation parameter:
                    symbol = parameter.Parameter;
                    break;
                default:
                    return;
            }

            // an origin's out parameter is where its text is made
            if (symbol is IParameterSymbol filled ? !HeldAsPlain(filled) : MarkOf(symbol) == Mark.None)
            {
                return;
            }
            Report(reporter, value, node => DiagnosticFor(symbol, node));
        }

        /// <summary>
        /// A local function's or a lambda's own attributes, its parameters' attributes and its
        /// marked parameters' defaults, each checked as a member's are.
        /// </summary>
        private static void AnalyzeSignature(SyntaxNodeAnalysisContext context)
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
                            AnalyzeArguments(reporter, creation.Arguments);
                            break;
                        case ISimpleAssignmentOperation assignment:
                            AnalyzeAssignment(reporter, assignment);
                            break;
                    }
                }
            }

            foreach (var parameter in LocalSignature.Parameters(context.Node))
            {
                if (parameter.Default is null
                        || !(context.SemanticModel.GetDeclaredSymbol(parameter, context.CancellationToken) is IParameterSymbol symbol)
                        || !SymbolIsLocalized(symbol))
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
                    Report(reporter, value, node => DiagnosticFor(symbol, node));
                }
            }
        }

        /// <summary>
        /// What a marked field, property or parameter is declared with:
        /// <c>[Localized] string Title = "raw";</c>, and a parameter's default.
        /// </summary>
        private static void AnalyzeInitializer(OperationAnalysisContext context)
        {
            switch (context.Operation)
            {
                case IFieldInitializerOperation fields:
                    foreach (var field in fields.InitializedFields)
                    {
                        if (SymbolIsLocalized(field))
                        {
                            Report(new Reporter(context), fields.Value, node => DiagnosticFor(field, node));
                        }
                    }
                    break;
                case IPropertyInitializerOperation properties:
                    foreach (var property in properties.InitializedProperties)
                    {
                        if (SymbolIsLocalized(property))
                        {
                            Report(new Reporter(context), properties.Value, node => DiagnosticFor(property, node));
                        }
                    }
                    break;
                case IParameterInitializerOperation parameter:
                    if (SymbolIsLocalized(parameter.Parameter))
                    {
                        Report(new Reporter(context), parameter.Value, node => DiagnosticFor(parameter.Parameter, node));
                    }
                    break;
            }
        }

        /// <summary>
        /// What a plainly marked member hands back: each <c>return</c>, expression body and
        /// <c>yield return</c> of a method marked <c>[return: Localized]</c>, and of a marked
        /// property's getter, must be localized as an argument must. A member marked
        /// <c>Origin = true</c> makes its text and is not looked at. The method is the lambda or
        /// local function the return sits in, where it sits in one.
        /// </summary>
        private static void AnalyzeReturn(OperationAnalysisContext context)
        {
            var returned = ((IReturnOperation)context.Operation).ReturnedValue;
            if (returned is null)
            {
                return;
            }

            var method = context.ContainingSymbol as IMethodSymbol;
            for (var parent = context.Operation.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation lambda)
                {
                    method = lambda.Symbol;
                    break;
                }
                if (parent is ILocalFunctionOperation local)
                {
                    method = local.Symbol;
                    break;
                }
            }
            if (method is null)
            {
                return;
            }

            Mark mark;
            IPropertySymbol property = null;
            if (method.MethodKind == MethodKind.PropertyGet && method.AssociatedSymbol is IPropertySymbol owner)
            {
                // a getter's own mark, or its property's, is told as the property's getter
                mark = OwnMark(method.GetReturnTypeAttributes());
                if (mark == Mark.None)
                {
                    mark = MarkOf(owner);
                }
                property = mark == Mark.None ? null : owner;
                if (mark == Mark.None)
                {
                    mark = ReturnMarkOf(method);
                }
            }
            else
            {
                mark = ReturnMarkOf(method);
            }
            if (mark != Mark.Plain)
            {
                return;
            }

            foreach (var part in TextParts(returned))
            {
                foreach (var node in Unlocalized(part, context.CancellationToken))
                {
                    context.ReportDiagnostic(property is null
                        ? Diagnostic.Create(ReturnDiagnostic, node.GetLocation(), GetMethodName(method))
                        : Diagnostic.Create(
                                GetterDiagnostic,
                                node.GetLocation(),
                                property.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)));
                }
            }
        }

        /// <summary>
        /// The parts of a returned value that are text the rule can read, each arm of a
        /// <c>?:</c>, a <c>??</c> or a switch taken on its own: an arm that is no text, a number
        /// or a held array, is taken at the mark's word, as a whole return of it would be.
        /// </summary>
        private static IEnumerable<IOperation> TextParts(IOperation returned)
        {
            var inner = returned;
            while (inner is IConversionOperation conversion)
            {
                inner = conversion.Operand;
            }
            switch (inner)
            {
                case IConditionalOperation conditional:
                    return conditional.WhenFalse is null
                        ? TextParts(conditional.WhenTrue)
                        : TextParts(conditional.WhenTrue).Concat(TextParts(conditional.WhenFalse));
                case ICoalesceOperation coalesce:
                    return TextParts(coalesce.Value).Concat(TextParts(coalesce.WhenNull));
                case ISwitchExpressionOperation choice:
                    return choice.Arms.SelectMany(arm => TextParts(arm.Value));
                default:
                    return IsText(inner) ? new[] { returned } : Enumerable.Empty<IOperation>();
            }
        }

        /// <summary>
        /// Whether a returned value is text the rule can read: a <c>string</c>, or an array or a
        /// collection written out. Anything else, a <c>Task&lt;string&gt;</c> made by hand or a
        /// query, is taken at its mark's word.
        /// </summary>
        private static bool IsText(IOperation returned)
        {
            var type = returned.Type;
            if (type != null && type.SpecialType == SpecialType.System_String)
            {
                return true;
            }
            switch (returned)
            {
                case IArrayCreationOperation array:
                    return array.Initializer != null && HoldsStrings(type);
                case ICollectionExpressionOperation _:
                    return HoldsStrings(type);
                case IObjectCreationOperation creation:
                    return creation.Initializer != null && HoldsStrings(type);
                default:
                    return false;
            }
        }

        /// <summary>Whether an array's or a collection's elements are strings, by its type.</summary>
        private static bool HoldsStrings(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array)
            {
                return array.ElementType.SpecialType == SpecialType.System_String;
            }
            if (type is INamedTypeSymbol named)
            {
                foreach (var argument in named.TypeArguments)
                {
                    if (argument.SpecialType == SpecialType.System_String)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Reports each expression in <paramref name="value"/> that is not localized.</summary>
        private static void Report(Reporter reporter, IOperation value, Func<SyntaxNode, Diagnostic> diagnostic)
        {
            foreach (var node in Unlocalized(value, reporter.CancellationToken))
            {
                reporter.Report(diagnostic(node));
            }
        }

        /// <summary>
        /// Each expression in <paramref name="value"/> that is not localized. What the compiler
        /// gathered into a <c>params</c> array or collection is taken element by element, as
        /// written; anything else by its own expression, which
        /// <see cref="FindLocalizationErrors(SemanticModel, ExpressionSyntax, CancellationToken)"/> looks into.
        /// </summary>
        private static List<SyntaxNode> Unlocalized(IOperation value, CancellationToken cancellationToken)
        {
            var found = new List<SyntaxNode>();
            while (value is IConversionOperation conversion && conversion.IsImplicit)
            {
                value = conversion.Operand;
            }

            var gathered = ImmutableArray<IOperation>.Empty;
            if (value.IsImplicit && value is IArrayCreationOperation array && array.Initializer != null)
            {
                gathered = array.Initializer.ElementValues;
            }
            else if (value.IsImplicit && value is ICollectionExpressionOperation collection)
            {
                gathered = collection.Elements;
            }
            else
            {
                gathered = ImmutableArray.Create(value);
            }

            foreach (var written in gathered)
            {
                if (written.Syntax is ExpressionSyntax expression && written.SemanticModel != null)
                {
                    found.AddRange(FindLocalizationErrors(written.SemanticModel, expression, cancellationToken));
                }
            }
            return found;
        }

        /// <summary>The diagnostic for a non-localized expression at <paramref name="node"/>, named for the target it was handed to.</summary>
        private static Diagnostic DiagnosticFor(ISymbol target, SyntaxNode node)
        {
            switch (target)
            {
                case IFieldSymbol field:
                    return Diagnostic.Create(
                            FieldAssignmentDiagnostic,
                            node.GetLocation(),
                            field.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat));
                case IPropertySymbol property:
                    return Diagnostic.Create(
                            PropertyAssignmentDiagnostic,
                            node.GetLocation(),
                            property.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat));
                case IParameterSymbol parameter:
                    switch (parameter.ContainingSymbol)
                    {
                        case IMethodSymbol constructor when constructor.MethodKind == MethodKind.Constructor:
                            return Diagnostic.Create(
                                    ConstructorParameterDiagnostic,
                                    node.GetLocation(),
                                    GetArgumentName(parameter),
                                    OrQuestionMark(constructor.ContainingType?.Name));
                        case IPropertySymbol indexer:
                            return Diagnostic.Create(
                                    IndexerParameterDiagnostic,
                                    node.GetLocation(),
                                    GetArgumentName(parameter),
                                    OrQuestionMark(indexer.ContainingType?.Name));
                        case IMethodSymbol method:
                            return Diagnostic.Create(
                                    MethodParameterDiagnostic,
                                    node.GetLocation(),
                                    GetArgumentName(parameter),
                                    GetMethodName(method));
                        default:
                            return Diagnostic.Create(
                                    MethodParameterDiagnostic,
                                    node.GetLocation(),
                                    GetArgumentName(parameter),
                                    OrQuestionMark(parameter.ContainingSymbol?.Name));
                    }
                default:
                    throw new InvalidOperationException("should never happen?!");
            }
        }

        /// <summary>Scan <paramref name="expression"/> for all localization errors.</summary>
        /// <returns>A sequence of syntax nodes which require diagnostics.</returns>
        private static IEnumerable<SyntaxNode> FindLocalizationErrors(
                SemanticModel semanticModel,
                ExpressionSyntax expression,
                CancellationToken cancellationToken)
        {
            // `visited` guards against cycles when tracing a local back to the values assigned to it.
            return FindLocalizationErrors(
                    semanticModel, expression, cancellationToken,
                    new Trace());
        }
        private static IEnumerable<SyntaxNode> FindLocalizationErrors(
                SemanticModel semanticModel,
                ExpressionSyntax expression,
                CancellationToken cancellationToken,
                Trace visited)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    foreach (var node in FindLocalizationErrors(semanticModel, parenthesized.Expression, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                case AwaitExpressionSyntax await:
                    foreach (var node in FindLocalizationErrors(semanticModel, await.Expression, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                // a cast or a ! is looked through as IsLocalizationError looks, so the arm under it lights up
                case CastExpressionSyntax cast:
                    foreach (var node in FindLocalizationErrors(semanticModel, cast.Expression, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                case PostfixUnaryExpressionSyntax suppressed
                        when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    foreach (var node in FindLocalizationErrors(semanticModel, suppressed.Operand, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                case ConditionalExpressionSyntax conditional:
                    foreach (var node in FindLocalizationErrors(semanticModel, conditional.WhenTrue, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    foreach (var node in FindLocalizationErrors(semanticModel, conditional.WhenFalse, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                case SwitchExpressionSyntax @switch:
                    {
                        var arms = @switch.Arms;
                        for (var i = 0; i < arms.Count; ++i)
                        {
                            foreach (var node in FindLocalizationErrors(semanticModel, arms[i].Expression, cancellationToken, visited))
                            {
                                yield return node;
                            }
                        }
                        break;
                    }
                // a ?? b hands on one side or the other: each is looked into as an arm of a ?: is
                case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
                    foreach (var node in FindLocalizationErrors(semanticModel, coalesce.Left, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    foreach (var node in FindLocalizationErrors(semanticModel, coalesce.Right, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                // as is looked through as a cast is
                case BinaryExpressionSyntax retyped when retyped.IsKind(SyntaxKind.AsExpression):
                    foreach (var node in FindLocalizationErrors(semanticModel, retyped.Left, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                // an assignment used as a value is the value assigned
                case AssignmentExpressionSyntax assigned when assigned.IsKind(SyntaxKind.SimpleAssignmentExpression):
                    foreach (var node in FindLocalizationErrors(semanticModel, assigned.Right, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                // a ??= b used as a value is a ?? b
                case AssignmentExpressionSyntax defaulted when defaulted.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                    foreach (var node in FindLocalizationErrors(semanticModel, defaulted.Left, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    foreach (var node in FindLocalizationErrors(semanticModel, defaulted.Right, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                // a throw in a value's place hands on nothing
                case ThrowExpressionSyntax _:
                    break;
                // an array's or a collection's elements are each a text: the raw one lights up, not the lot
                case BaseObjectCreationExpressionSyntax creation when IsGatheredCollection(semanticModel, creation, cancellationToken):
                    if (creation.Initializer != null)
                    {
                        foreach (var element in creation.Initializer.Expressions)
                        {
                            // { key, value } is a pair, no text of its own to judge
                            if (element is InitializerExpressionSyntax)
                            {
                                continue;
                            }
                            foreach (var node in FindLocalizationErrors(semanticModel, element, cancellationToken, visited))
                            {
                                yield return node;
                            }
                        }
                    }
                    break;
                case ArrayCreationExpressionSyntax array when array.Initializer is null:
                    // new string[n] holds no text yet
                    break;
                case ArrayCreationExpressionSyntax array when array.Initializer != null:
                    foreach (var node in FindLocalizationErrors(semanticModel, array.Initializer, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                case ImplicitArrayCreationExpressionSyntax array:
                    foreach (var node in FindLocalizationErrors(semanticModel, array.Initializer, cancellationToken, visited))
                    {
                        yield return node;
                    }
                    break;
                case InitializerExpressionSyntax initializer when initializer.IsKind(SyntaxKind.ArrayInitializerExpression):
                    foreach (var element in initializer.Expressions)
                    {
                        foreach (var node in FindLocalizationErrors(semanticModel, element, cancellationToken, visited))
                        {
                            yield return node;
                        }
                    }
                    break;
                case CollectionExpressionSyntax collection:
                    foreach (var element in collection.Elements)
                    {
                        // a spread brings in a collection made elsewhere
                        if (element is ExpressionElementSyntax written)
                        {
                            foreach (var node in FindLocalizationErrors(semanticModel, written.Expression, cancellationToken, visited))
                            {
                                yield return node;
                            }
                        }
                    }
                    break;
                default:
                    if (IsLocalizationError(semanticModel, expression, cancellationToken, visited))
                    {
                        yield return expression;
                    }
                    break;
            }
        }

        /// <summary>
        /// Whether <paramref name="creation"/> makes a collection from nothing but the elements
        /// written in its braces, if any: no argument, and no member assigned. Such a collection
        /// holds its elements' text and none of its own.
        /// </summary>
        private static bool IsGatheredCollection(
                SemanticModel semanticModel,
                BaseObjectCreationExpressionSyntax creation,
                CancellationToken cancellationToken)
        {
            if (creation.ArgumentList != null && creation.ArgumentList.Arguments.Count > 0
                    || creation.Initializer != null && !creation.Initializer.IsKind(SyntaxKind.CollectionInitializerExpression))
            {
                return false;
            }
            var made = semanticModel.GetTypeInfo(creation, cancellationToken).Type;
            if (made is null)
            {
                return false;
            }
            foreach (var implemented in made.AllInterfaces)
            {
                if (implemented.SpecialType == SpecialType.System_Collections_IEnumerable)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Whether <paramref name="symbol"/> is one of the framework's empty values:
        /// <c>string.Empty</c>, <c>Array.Empty&lt;T&gt;()</c>, <c>ImmutableArray&lt;T&gt;.Empty</c>.
        /// </summary>
        private static bool IsFrameworkEmpty(ISymbol symbol)
        {
            if (symbol is null || !symbol.IsStatic || symbol.Name != "Empty")
            {
                return false;
            }
            if (symbol is IMethodSymbol method && method.Parameters.Length > 0)
            {
                return false;
            }
            var space = symbol.ContainingNamespace;
            while (space != null && !space.IsGlobalNamespace && !space.ContainingNamespace.IsGlobalNamespace)
            {
                space = space.ContainingNamespace;
            }
            return space != null && space.Name == "System";
        }

        /// <summary>
        /// One walk's trace of the locals it meets: those being judged, so a cycle of
        /// assignments ends, and those judged, so a local reached by two paths is judged once.
        /// </summary>
        private sealed class Trace
        {
            public readonly HashSet<ISymbol> InProgress = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            public readonly Dictionary<ISymbol, bool> Verdicts = new Dictionary<ISymbol, bool>(SymbolEqualityComparer.Default);
            /// <summary>How many times a cycle was cut: a verdict reached across one is not kept.</summary>
            public int Cuts;
        }

        /// <summary>What a mark says of the member that carries it, or that answers to it.</summary>
        private enum Mark
        {
            /// <summary>No mark: the member is no localized text's.</summary>
            None,
            /// <summary><c>[Localized]</c>: it holds or hands on localized text, which is checked.</summary>
            Plain,
            /// <summary><c>[Localized(Origin = true)]</c>: it makes localized text, and vouches for it.</summary>
            Origin,
        }

        // a member's mark, and a method's return's, found once. The tables hold their symbols
        // weakly and a boxed answer beside each, so they keep no compilation alive, which is
        // what RS1008 guards against
#pragma warning disable RS1008
        private static readonly ConditionalWeakTable<ISymbol, object> Marks = new ConditionalWeakTable<ISymbol, object>();
        private static readonly ConditionalWeakTable<ISymbol, object> ReturnMarks = new ConditionalWeakTable<ISymbol, object>();
#pragma warning restore RS1008
        private static readonly object[] Boxed = { Mark.None, Mark.Plain, Mark.Origin };

        /// <summary>Determine whether <paramref name="symbol"/> is marked <c>[Localized]</c>, plainly or as an origin.</summary>
        private static bool SymbolIsLocalized(ISymbol symbol)
        {
            return MarkOf(symbol) != Mark.None;
        }
        /// <summary>Determine whether the method's return value is marked <c>[return: Localized]</c>, plainly or as an origin.</summary>
        private static bool MethodReturnsLocalized(IMethodSymbol symbol)
        {
            return ReturnMarkOf(symbol) != Mark.None;
        }

        /// <summary>
        /// The mark of a parameter, a property or a field: its own, a record's other half's
        /// (<see cref="RecordMarks"/>), or, for one that carries none, the mark of the member it
        /// overrides or implements, as PTL002 reads <c>[WordsKey]</c>.
        /// </summary>
        private static Mark MarkOf(ISymbol symbol)
        {
            if (symbol is null)
            {
                return Mark.None;
            }
            // List<string>.Add is List<T>.Add to its marks, and one entry in the table
            symbol = symbol.OriginalDefinition;
            if (Marks.TryGetValue(symbol, out var known))
            {
                return (Mark)known;
            }

            var mark = OwnMark(symbol.GetAttributes());
            if (mark == Mark.None)
            {
                foreach (var same in RecordMarks.Group(symbol))
                {
                    mark = OwnMark(same.GetAttributes());
                    if (mark != Mark.None)
                    {
                        break;
                    }
                }
            }
            // { [return: Localized] get; } marks what the property hands back
            if (mark == Mark.None && symbol is IPropertySymbol read && read.GetMethod != null)
            {
                mark = OwnMark(read.GetMethod.GetReturnTypeAttributes());
            }
            if (mark == Mark.None)
            {
                switch (symbol)
                {
                    case IParameterSymbol parameter:
                        mark = Inherited(parameter.ContainingSymbol, member =>
                        {
                            var parameters = member is IMethodSymbol method
                                ? method.Parameters
                                : ((IPropertySymbol)member).Parameters;
                            return parameter.Ordinal < parameters.Length ? MarkOf(parameters[parameter.Ordinal]) : Mark.None;
                        });
                        break;
                    case IPropertySymbol property:
                        mark = Inherited(property, MarkOf);
                        break;
                }
            }

            var found = Boxed[(int)mark];
            Marks.GetValue(symbol, _ => found);
            return mark;
        }

        /// <summary>The mark on a method's return: its own, or that of the method it overrides or implements.</summary>
        private static Mark ReturnMarkOf(IMethodSymbol method)
        {
            if (method is null)
            {
                return Mark.None;
            }
            method = (method.ReducedFrom ?? method).OriginalDefinition;
            if (ReturnMarks.TryGetValue(method, out var known))
            {
                return (Mark)known;
            }

            var mark = OwnMark(method.GetReturnTypeAttributes());
            if (mark == Mark.None)
            {
                mark = Inherited(method, member => member is IMethodSymbol basis ? ReturnMarkOf(basis) : Mark.None);
            }

            var found = Boxed[(int)mark];
            ReturnMarks.GetValue(method, _ => found);
            return mark;
        }

        /// <summary>
        /// The mark a member with none of its own answers to: the nearest up its override
        /// chain, else an interface member's that it implements, and where two of those
        /// disagree the plain one, which is checked.
        /// </summary>
        private static Mark Inherited(ISymbol member, Func<ISymbol, Mark> markOf)
        {
            if (!(member is IMethodSymbol) && !(member is IPropertySymbol))
            {
                return Mark.None;
            }
            ISymbol overridden = member is IMethodSymbol method
                ? (ISymbol)method.OverriddenMethod
                : ((IPropertySymbol)member).OverriddenProperty;

            var implemented = Mark.None;
            foreach (var basis in WordsKeyAnalyzer.BaseMembers(member, null))
            {
                var mark = markOf(basis);
                if (mark == Mark.None)
                {
                    continue;
                }
                if (overridden != null && SymbolEqualityComparer.Default.Equals(basis, overridden))
                {
                    return mark;
                }
                if (mark == Mark.Plain || implemented == Mark.None)
                {
                    implemented = mark;
                }
            }
            return implemented;
        }

        /// <summary>What the attributes of one declaration say: <c>Origin = true</c> makes the mark an origin's.</summary>
        private static Mark OwnMark(ImmutableArray<AttributeData> attributes)
        {
            for (int i = 0; i < attributes.Length; i++)
            {
                var type = attributes[i].AttributeClass;
                if (type is null || type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) != LocalizationAttributeName)
                {
                    continue;
                }
                foreach (var named in attributes[i].NamedArguments)
                {
                    if (named.Key == "Origin"
                            && named.Value.Kind != TypedConstantKind.Array
                            && named.Value.Value is bool origin
                            && origin)
                    {
                        return Mark.Origin;
                    }
                }
                return Mark.Plain;
            }
            return Mark.None;
        }

        /// <summary>
        /// Determine whether <paramref name="expression"/> fails to produce a localized
        /// value: it neither reads a <c>[Localized]</c> member nor invokes a method
        /// marked <c>[return: Localized]</c>, nor is <c>null</c>, <c>default</c>, <c>""</c> or
        /// <c>string.Empty</c>, which are no text at all (looking through parentheses, <c>await</c>, casts, <c>!</c>,
        /// conditional access, conditionals, and switch expressions).
        /// </summary>
        private static bool IsLocalizationError(
                SemanticModel semanticModel,
                ExpressionSyntax expression,
                CancellationToken cancellationToken,
                Trace visited)
        {
            switch (expression)
            {
                case NameSyntax identifier:
                    {
                        if (!(semanticModel.GetSymbolInfo(identifier, cancellationToken).Symbol is ISymbol symbol))
                        {
                            return true;
                        }

                        // A local can't carry [Localized]; instead trace the value(s) it holds so an
                        // intermediary (`var s = LocalizedThing; Use(s);`) isn't a false positive.
                        if (symbol is ILocalSymbol local)
                        {
                            return LocalIsLocalizationError(semanticModel, local, cancellationToken, visited);
                        }
                        // `value` in a marked property's setter is the property's own text
                        if (symbol is IParameterSymbol assigned
                                && assigned.ContainingSymbol is IMethodSymbol setter
                                && setter.MethodKind == MethodKind.PropertySet
                                && assigned.Ordinal == setter.Parameters.Length - 1
                                && SymbolIsLocalized(setter.AssociatedSymbol))
                        {
                            return false;
                        }

                        return !SymbolIsLocalized(symbol);
                    }
                // and so is `field` in any of its accessors
                case FieldExpressionSyntax backing:
                    return !(semanticModel.GetSymbolInfo(backing, cancellationToken).Symbol is IFieldSymbol held)
                        || !SymbolIsLocalized(held) && !SymbolIsLocalized(held.AssociatedSymbol);
                // string.Empty is no text, as "" is, and nor is another of the framework's empties
                case MemberAccessExpressionSyntax empty
                        when empty.Name.Identifier.ValueText == "Empty"
                        && IsFrameworkEmpty(semanticModel.GetSymbolInfo(empty, cancellationToken).Symbol):
                    return false;
                case MemberAccessExpressionSyntax memberAccess:
                    return IsLocalizationError(semanticModel, memberAccess.Name, cancellationToken, visited);
                case ElementAccessExpressionSyntax elementAccess:
                    {
                        if (!(semanticModel.GetSymbolInfo(elementAccess, cancellationToken).Symbol is ISymbol symbol))
                        {
                            // an array has no indexer to mark: its element is as localized as it is
                            return !(semanticModel.GetTypeInfo(elementAccess.Expression, cancellationToken).Type is IArrayTypeSymbol)
                                || IsLocalizationError(semanticModel, elementAccess.Expression, cancellationToken, visited);
                        }

                        return !SymbolIsLocalized(symbol);
                    }
                // an array or a collection is localized when each of its elements is, and none is
                // when it has none
                case ArrayCreationExpressionSyntax _:
                case ImplicitArrayCreationExpressionSyntax _:
                case CollectionExpressionSyntax _:
                case InitializerExpressionSyntax initializer when initializer.IsKind(SyntaxKind.ArrayInitializerExpression):
                case BaseObjectCreationExpressionSyntax creation when IsGatheredCollection(semanticModel, creation, cancellationToken):
                    foreach (var _ in FindLocalizationErrors(semanticModel, expression, cancellationToken, visited))
                    {
                        return true;
                    }
                    return false;
                case ParenthesizedExpressionSyntax parenthesized:
                    return IsLocalizationError(semanticModel, parenthesized.Expression, cancellationToken, visited);
                case AwaitExpressionSyntax await:
                    return IsLocalizationError(semanticModel, await.Expression, cancellationToken, visited);
                // null, default and the empty string are no text, not text left unlocalized: a
                // marked member may hold none
                case LiteralExpressionSyntax literal
                        when literal.IsKind(SyntaxKind.NullLiteralExpression)
                        || literal.IsKind(SyntaxKind.DefaultLiteralExpression)
                        || literal.IsKind(SyntaxKind.StringLiteralExpression) && literal.Token.ValueText.Length == 0:
                    return false;
                case DefaultExpressionSyntax _:
                    return false;
                case CastExpressionSyntax cast:
                    return IsLocalizationError(semanticModel, cast.Expression, cancellationToken, visited);
                case PostfixUnaryExpressionSyntax suppressed
                        when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    return IsLocalizationError(semanticModel, suppressed.Operand, cancellationToken, visited);
                case InvocationExpressionSyntax invocation:
                    {
                        if (!(semanticModel.GetSymbolInfo(invocation.Expression, cancellationToken).Symbol is IMethodSymbol symbol))
                        {
                            return true;
                        }
                        // task.ConfigureAwait(false) is the task, awaited another way: the framework's,
                        // on a task, a value task or an async stream, not any method of the name
                        if (symbol.Name == "ConfigureAwait"
                                && symbol.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks"
                                && invocation.Expression is MemberAccessExpressionSyntax configured)
                        {
                            return IsLocalizationError(semanticModel, configured.Expression, cancellationToken, visited);
                        }
                        // Array.Empty<string>() is no text
                        if (invocation.ArgumentList.Arguments.Count == 0 && IsFrameworkEmpty(symbol))
                        {
                            return false;
                        }

                        return !MethodReturnsLocalized(symbol.ReducedFrom ?? symbol);
                    }
                case ConditionalAccessExpressionSyntax conditional:
                    // x?[0] on an array has no indexer to mark: its element is as localized as it is
                    if (conditional.WhenNotNull is ElementBindingExpressionSyntax index
                            && semanticModel.GetSymbolInfo(index, cancellationToken).Symbol is null)
                    {
                        return !(semanticModel.GetTypeInfo(conditional.Expression, cancellationToken).Type is IArrayTypeSymbol)
                            || IsLocalizationError(semanticModel, conditional.Expression, cancellationToken, visited);
                    }
                    return IsLocalizationError(semanticModel, conditional.WhenNotNull, cancellationToken, visited);
                // what follows a ?. : the member or the indexer it reads
                case MemberBindingExpressionSyntax member:
                    return !(semanticModel.GetSymbolInfo(member, cancellationToken).Symbol is ISymbol read) || !SymbolIsLocalized(read);
                case ElementBindingExpressionSyntax element:
                    return !(semanticModel.GetSymbolInfo(element, cancellationToken).Symbol is ISymbol indexer) || !SymbolIsLocalized(indexer);
                case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
                    return IsLocalizationError(semanticModel, coalesce.Left, cancellationToken, visited)
                        || IsLocalizationError(semanticModel, coalesce.Right, cancellationToken, visited);
                case BinaryExpressionSyntax retyped when retyped.IsKind(SyntaxKind.AsExpression):
                    return IsLocalizationError(semanticModel, retyped.Left, cancellationToken, visited);
                case AssignmentExpressionSyntax assigned when assigned.IsKind(SyntaxKind.SimpleAssignmentExpression):
                    return IsLocalizationError(semanticModel, assigned.Right, cancellationToken, visited);
                case AssignmentExpressionSyntax defaulted when defaulted.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                    return IsLocalizationError(semanticModel, defaulted.Left, cancellationToken, visited)
                        || IsLocalizationError(semanticModel, defaulted.Right, cancellationToken, visited);
                case ThrowExpressionSyntax _:
                    return false;
                case ConditionalExpressionSyntax conditional:
                    return IsLocalizationError(semanticModel, conditional.WhenTrue, cancellationToken, visited)
                        || IsLocalizationError(semanticModel, conditional.WhenFalse, cancellationToken, visited);
                case SwitchExpressionSyntax @switch:
                    {
                        var arms = @switch.Arms;
                        for (var i = 0; i < arms.Count; ++i)
                        {
                            if (IsLocalizationError(semanticModel, arms[i].Expression, cancellationToken, visited))
                            {
                                return true;
                            }
                        }
                        return false;
                    }
                default:
                    return true;
            }
        }

        /// <summary>
        /// What a scope does to the locals in it, gathered in one walk: what is assigned to each,
        /// what fills an array or a collection it holds, and what <c>out</c> arguments fill it.
        /// With them, each local's verdict once it is reached.
        /// </summary>
        /// <summary>The expression under the <c>!</c>s that only quiet a nullable warning: <c>lines!</c> is <c>lines</c>.</summary>
        private static ExpressionSyntax Unforgiven(ExpressionSyntax expression)
        {
            while (expression is PostfixUnaryExpressionSyntax forgiven && forgiven.IsKind(SyntaxKind.SuppressNullableWarningExpression))
            {
                expression = forgiven.Operand;
            }
            return expression;
        }

        private sealed class ScopeFacts
        {
            public readonly Dictionary<ISymbol, LocalFacts> Locals = new Dictionary<ISymbol, LocalFacts>(SymbolEqualityComparer.Default);
            public readonly ConcurrentDictionary<ISymbol, bool> Verdicts = new ConcurrentDictionary<ISymbol, bool>(SymbolEqualityComparer.Default);

            public LocalFacts Of(ISymbol local)
            {
                if (!Locals.TryGetValue(local, out var facts))
                {
                    Locals.Add(local, facts = new LocalFacts());
                }
                return facts;
            }
        }

        private sealed class LocalFacts
        {
            public readonly List<ExpressionSyntax> Sources = new List<ExpressionSyntax>();
            /// <summary>An <c>out</c> argument whose parameter is marked fills the local.</summary>
            public bool Filled;
            /// <summary>One whose parameter is not marked does.</summary>
            public bool FilledRaw;
        }

        // A scope's facts, found at the first local traced in it, kept per compilation: the IDE
        // hands an unchanged tree's nodes to the next compilation, and the facts name the locals
        // of the one they were gathered in. Both tables hold their keys weakly, so they keep no
        // compilation alive
#pragma warning disable RS1008
        private static readonly ConditionalWeakTable<Compilation, ConditionalWeakTable<SyntaxNode, ScopeFacts>> Scopes
            = new ConditionalWeakTable<Compilation, ConditionalWeakTable<SyntaxNode, ScopeFacts>>();
#pragma warning restore RS1008

        /// <summary>
        /// A local variable is a localization error unless <em>every</em> value flowing into it is
        /// localized: its initializer, what a <c>foreach</c> or a pattern gives it, every
        /// assignment to it in its scope, and the parameter of every <c>out</c> argument that
        /// fills it. Any non-localized source, or none found, makes it an error. Its scope is
        /// walked once and its verdict kept, so a local used a thousand times is traced once.
        /// </summary>
        private static bool LocalIsLocalizationError(
                SemanticModel semanticModel,
                ILocalSymbol local,
                CancellationToken cancellationToken,
                Trace visited)
        {
            if (visited.Verdicts.TryGetValue(local, out var judged))
            {
                return judged;
            }

            SyntaxNode scope = null;
            var sources = new List<ExpressionSyntax>();
            foreach (var reference in local.DeclaringSyntaxReferences)
            {
                var declared = reference.GetSyntax(cancellationToken);
                if (declared is VariableDeclaratorSyntax declarator && declarator.Initializer != null)
                {
                    sources.Add(declarator.Initializer.Value);
                }
                // a foreach variable is one of its collection's texts
                if (declared is ForEachStatementSyntax each)
                {
                    sources.Add(each.Expression);
                }
                // a pattern's variable is the value matched, where the pattern is the whole match
                if (declared is SingleVariableDesignationSyntax designation && designation.Parent is PatternSyntax pattern)
                {
                    if (pattern.Parent is IsPatternExpressionSyntax match)
                    {
                        sources.Add(match.Expression);
                    }
                    else if (pattern.Parent is SwitchExpressionArmSyntax arm && arm.Parent is SwitchExpressionSyntax choice)
                    {
                        sources.Add(choice.GoverningExpression);
                    }
                    else if (pattern.Parent is CasePatternSwitchLabelSyntax label
                        && label.Parent is SwitchSectionSyntax section
                        && section.Parent is SwitchStatementSyntax statement)
                    {
                        sources.Add(statement.Expression);
                    }
                }
                if (scope is null)
                {
                    scope = ScopeOf(declared);
                }
            }

            var facts = scope is null ? null : FactsOf(scope, semanticModel, cancellationToken);
            if (facts != null && facts.Verdicts.TryGetValue(local, out judged))
            {
                visited.Verdicts[local] = judged;
                return judged;
            }
            // Already being judged further up the stack (e.g. `a = a`): don't recurse into it again.
            if (!visited.InProgress.Add(local))
            {
                visited.Cuts++;
                return false;
            }

            var cuts = visited.Cuts;
            var raw = false;
            try
            {
                var filled = false;
                var filledRaw = false;
                if (facts != null && facts.Locals.TryGetValue(local, out var filling))
                {
                    sources.AddRange(filling.Sources);
                    filled = filling.Filled;
                    filledRaw = filling.FilledRaw;
                }
                if (filledRaw || sources.Count == 0 && !filled)
                {
                    // Filled by an unmarked out parameter, or no visible initializer, assignment or out
                    // argument to inspect — can't prove it's localized.
                    raw = true;
                    return true;
                }

                foreach (var source in sources)
                {
                    if (IsLocalizationError(semanticModel, source, cancellationToken, visited))
                    {
                        raw = true;
                        return true;
                    }
                }
                return false;
            }
            finally
            {
                visited.InProgress.Remove(local);
                // a verdict reached past a cut cycle may have taken a raw local on trust
                if (raw || cuts == visited.Cuts)
                {
                    visited.Verdicts[local] = raw;
                    if (facts != null)
                    {
                        facts.Verdicts[local] = raw;
                    }
                }
            }
        }

        /// <summary>
        /// The facts of a scope, gathered at its first asking: one walk of its nodes, and the
        /// semantic model asked only where a name stands, since nothing else can be a local.
        /// </summary>
        private static ScopeFacts FactsOf(SyntaxNode scope, SemanticModel semanticModel, CancellationToken cancellationToken)
        {
            var scopes = Scopes.GetValue(semanticModel.Compilation, _ => new ConditionalWeakTable<SyntaxNode, ScopeFacts>());
            if (scopes.TryGetValue(scope, out var known))
            {
                return known;
            }

            var facts = new ScopeFacts();
            // the top-level statements are one scope, and the types under them none of it
            var nodes = scope is CompilationUnitSyntax unit
                ? unit.Members.OfType<GlobalStatementSyntax>().SelectMany(statement => statement.DescendantNodes())
                : scope.DescendantNodes();
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case AssignmentExpressionSyntax assignment
                            when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                            || assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                            || assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                        {
                            // lines[0] = text fills the array the local holds
                            var assigned = Unforgiven(assignment.Left is ElementAccessExpressionSyntax slot ? Unforgiven(slot.Expression) : assignment.Left);
                            if (assigned is IdentifierNameSyntax
                                    && semanticModel.GetSymbolInfo(assigned, cancellationToken).Symbol is ILocalSymbol target)
                            {
                                facts.Of(target).Sources.Add(assignment.Right);
                            }
                            break;
                        }
                    // and list.Add(text) the collection
                    case InvocationExpressionSyntax adding
                            when adding.ArgumentList.Arguments.Count == 1
                            && adding.Expression is MemberAccessExpressionSyntax added
                            && added.Name.Identifier.ValueText == "Add"
                            && Unforgiven(added.Expression) is IdentifierNameSyntax:
                        {
                            if (semanticModel.GetSymbolInfo(Unforgiven(added.Expression), cancellationToken).Symbol is ILocalSymbol target)
                            {
                                facts.Of(target).Sources.Add(adding.ArgumentList.Arguments[0].Expression);
                            }
                            break;
                        }
                    case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                        {
                            ISymbol target = null;
                            if (argument.Expression is DeclarationExpressionSyntax declaration)
                            {
                                if (declaration.Designation is SingleVariableDesignationSyntax single)
                                {
                                    target = semanticModel.GetDeclaredSymbol(single, cancellationToken);
                                }
                            }
                            else if (argument.Expression is IdentifierNameSyntax)
                            {
                                target = semanticModel.GetSymbolInfo(argument.Expression, cancellationToken).Symbol;
                            }
                            if (!(target is ILocalSymbol))
                            {
                                break;
                            }
                            if (semanticModel.GetOperation(argument, cancellationToken) is IArgumentOperation bound
                                    && bound.Parameter != null
                                    && SymbolIsLocalized(bound.Parameter))
                            {
                                facts.Of(target).Filled = true;
                            }
                            else
                            {
                                facts.Of(target).FilledRaw = true;
                            }
                            break;
                        }
                }
            }
            return scopes.GetValue(scope, _ => facts);
        }

        /// <summary>
        /// Where a local's assignments are looked for: the block that declares it, or, where no
        /// block does, the expression body, the lambda or the top-level statements it lives in.
        /// </summary>
        private static SyntaxNode ScopeOf(SyntaxNode declared)
        {
            for (var node = declared; node != null; node = node.Parent)
            {
                if (node is BlockSyntax
                        || node is ArrowExpressionClauseSyntax
                        || node is AnonymousFunctionExpressionSyntax)
                {
                    return node;
                }
                if (node is GlobalStatementSyntax)
                {
                    return node.Parent;
                }
                // an initializer's local goes no further than its member
                if (node is MemberDeclarationSyntax)
                {
                    return node;
                }
            }
            return null;
        }

        private static string GetArgumentName(IParameterSymbol parameterSymbol)
        {
            return OrQuestionMark(parameterSymbol.Name);
        }
        private static string GetMethodName(IMethodSymbol methodSymbol)
        {
            // a lambda has no name to give
            return methodSymbol.MethodKind == MethodKind.AnonymousFunction ? "lambda" : OrQuestionMark(methodSymbol.Name);
        }
        private static string OrQuestionMark(string text)
        {
            if (string.IsNullOrEmpty(text)) return "??";
            return text;
        }
    }
}
