using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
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
                    "The return of method `{0}` expects a localized value",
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
                    ReturnDiagnostic);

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
            context.RegisterOperationAction(AnalyzeReturn, OperationKind.Return);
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
                if (parameter is null
                        || parameter.RefKind is RefKind.Out
                        || argument.ArgumentKind == ArgumentKind.DefaultValue
                        || !SymbolIsLocalized(parameter))
                {
                    continue;
                }
                Report(reporter, argument.Value, node => DiagnosticFor(parameter, node));
            }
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

            if (SymbolIsLocalized(symbol))
            {
                Report(reporter, value, node => DiagnosticFor(symbol, node));
            }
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
                var value = context.SemanticModel.GetOperation(parameter.Default.Value, context.CancellationToken);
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
        /// What a method marked <c>[return: Localized]</c> returns, in a <c>return</c> statement
        /// or an expression body. Such a method is where text becomes localized as often as
        /// where it is passed on (a renderer's <c>ToString()</c>, a join of labels), and its
        /// mark is its word for that, so only what can be no translation is reported: a
        /// constant string. The method is the lambda or local function the return sits in,
        /// where it sits in one. A marked property's getter is taken at its word.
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

            if (method is null || !MethodReturnsLocalized(method))
            {
                return;
            }
            foreach (var node in Unlocalized(returned, context.CancellationToken))
            {
                var constant = returned.SemanticModel.GetConstantValue(node, context.CancellationToken);
                if (constant.HasValue && constant.Value is string)
                {
                    context.ReportDiagnostic(Diagnostic.Create(ReturnDiagnostic, node.GetLocation(), GetMethodName(method)));
                }
            }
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
                    new HashSet<ISymbol>(SymbolEqualityComparer.Default));
        }
        private static IEnumerable<SyntaxNode> FindLocalizationErrors(
                SemanticModel semanticModel,
                ExpressionSyntax expression,
                CancellationToken cancellationToken,
                HashSet<ISymbol> visited)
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

        /// <summary>Determine whether <paramref name="symbol"/> is marked <c>[Localized]</c>.</summary>
        private static bool SymbolIsLocalized(ISymbol symbol)
        {
            return ContainsLocalizedAttribute(symbol.GetAttributes())
                || RecordMarks.Twin(symbol) is ISymbol twin && ContainsLocalizedAttribute(twin.GetAttributes());
        }
        /// <summary>Determine whether the method's return value is marked <c>[return: Localized]</c>.</summary>
        private static bool MethodReturnsLocalized(IMethodSymbol symbol)
        {
            return ContainsLocalizedAttribute(symbol.GetReturnTypeAttributes());
        }
        private static bool ContainsLocalizedAttribute(ImmutableArray<AttributeData> attributes)
        {
            for (int i = 0; i < attributes.Length; i++)
            {
                var type = attributes[i].AttributeClass;
                var typeName = type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
                if (typeName == LocalizationAttributeName)
                {
                    return true;
                }
            }
            return false;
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
                HashSet<ISymbol> visited)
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

                        return !SymbolIsLocalized(symbol);
                    }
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
        /// A local variable is a localization error unless <em>every</em> value flowing into it is
        /// localized. Gathers the declarator initializer plus every simple assignment to the local in its
        /// enclosing block; any non-localized source (or none found) makes it an error. Handles the common
        /// intermediary case; branches and loops are treated conservatively.
        /// </summary>
        private static bool LocalIsLocalizationError(
                SemanticModel semanticModel,
                ILocalSymbol local,
                CancellationToken cancellationToken,
                HashSet<ISymbol> visited)
        {
            // Already being evaluated further up the stack (e.g. `a = a`): don't recurse into it again.
            if (!visited.Add(local))
            {
                return false;
            }

            // visited is the trace in progress and no verdict: once this local is judged it
            // leaves, so its next use is judged again and not waved through
            try
            {
                var sources = GetLocalValueExpressions(local, semanticModel, cancellationToken, out var filled, out var filledRaw);
                if (filledRaw || sources.Count == 0 && !filled)
                {
                    // Filled by an unmarked out parameter, or no visible initializer, assignment or out
                    // argument to inspect — can't prove it's localized.
                    return true;
                }

                foreach (var source in sources)
                {
                    if (IsLocalizationError(semanticModel, source, cancellationToken, visited))
                    {
                        return true;
                    }
                }
                return false;
            }
            finally
            {
                visited.Remove(local);
            }
        }

        /// <summary>
        /// The declarator initializer and every simple-assignment right-hand side for the local,
        /// and whether an <c>out</c> argument fills it: <paramref name="filled"/> by a marked
        /// parameter, which hands it localized text as a marked return does,
        /// <paramref name="filledRaw"/> by one that is not.
        /// </summary>
        private static List<ExpressionSyntax> GetLocalValueExpressions(
                ILocalSymbol local,
                SemanticModel semanticModel,
                CancellationToken cancellationToken,
                out bool filled,
                out bool filledRaw)
        {
            var results = new List<ExpressionSyntax>();
            filled = filledRaw = false;
            SyntaxNode scope = null;

            foreach (var reference in local.DeclaringSyntaxReferences)
            {
                var declared = reference.GetSyntax(cancellationToken);
                if (declared is VariableDeclaratorSyntax declarator && declarator.Initializer != null)
                {
                    results.Add(declarator.Initializer.Value);
                }
                if (scope is null)
                {
                    scope = ScopeOf(declared);
                }
            }

            if (scope != null)
            {
                foreach (var node in scope.DescendantNodes())
                {
                    switch (node)
                    {
                        case AssignmentExpressionSyntax assignment
                                when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                                || assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                                || assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                            {
                                var target = semanticModel.GetSymbolInfo(assignment.Left, cancellationToken).Symbol;
                                if (target != null && SymbolEqualityComparer.Default.Equals(target, local))
                                {
                                    results.Add(assignment.Right);
                                }
                                break;
                            }
                        case ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                            {
                                var target = argument.Expression is DeclarationExpressionSyntax declaration
                                    ? declaration.Designation is SingleVariableDesignationSyntax single
                                        ? semanticModel.GetDeclaredSymbol(single, cancellationToken)
                                        : null
                                    : semanticModel.GetSymbolInfo(argument.Expression, cancellationToken).Symbol;
                                if (target is null || !SymbolEqualityComparer.Default.Equals(target, local))
                                {
                                    break;
                                }
                                if (semanticModel.GetOperation(argument, cancellationToken) is IArgumentOperation bound
                                        && bound.Parameter != null
                                        && SymbolIsLocalized(bound.Parameter))
                                {
                                    filled = true;
                                }
                                else
                                {
                                    filledRaw = true;
                                }
                                break;
                            }
                    }
                }
            }

            return results;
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
                        || node is AnonymousFunctionExpressionSyntax
                        || node is CompilationUnitSyntax)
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
