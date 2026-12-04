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
                    c => AnalyzeArguments(c, ((IInvocationOperation)c.Operation).Arguments),
                    OperationKind.Invocation);
            context.RegisterOperationAction(
                    c => AnalyzeArguments(c, ((IObjectCreationOperation)c.Operation).Arguments),
                    OperationKind.ObjectCreation);
            context.RegisterOperationAction(
                    c => AnalyzeArguments(c, ((IPropertyReferenceOperation)c.Operation).Arguments),
                    OperationKind.PropertyReference);
            context.RegisterOperationAction(
                    AnalyzeAssignment,
                    OperationKind.SimpleAssignment,
                    OperationKind.CompoundAssignment);
            context.RegisterOperationAction(
                    AnalyzeInitializer,
                    OperationKind.FieldInitializer,
                    OperationKind.PropertyInitializer,
                    OperationKind.ParameterInitializer);
            context.RegisterOperationAction(AnalyzeReturn, OperationKind.Return);
        }

        /// <summary>
        /// A call's, a creation's or an indexer's arguments, each bound to its parameter by
        /// the compiler. An <c>out</c> parameter receives rather than gives, and an argument
        /// left out reads a default its declaration answers for (<see cref="AnalyzeInitializer"/>).
        /// </summary>
        private static void AnalyzeArguments(OperationAnalysisContext context, ImmutableArray<IArgumentOperation> arguments)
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
                Report(context, argument.Value, node => DiagnosticFor(parameter, node));
            }
        }

        /// <summary>
        /// A simple or <c>+=</c> assignment to a marked property or field, in a statement, an
        /// object initializer, a <c>with</c> or an attribute's <c>Name = value</c>, and, inside
        /// a method, to its own marked <c>ref</c> or <c>out</c> parameter.
        /// </summary>
        private static void AnalyzeAssignment(OperationAnalysisContext context)
        {
            IOperation target;
            IOperation value;
            switch (context.Operation)
            {
                case ISimpleAssignmentOperation simple:
                    target = simple.Target;
                    value = simple.Value;
                    break;
                case ICompoundAssignmentOperation compound when compound.OperatorKind == BinaryOperatorKind.Add:
                    target = compound.Target;
                    value = compound.Value;
                    break;
                default:
                    return;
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
                case IParameterReferenceOperation parameter
                        when parameter.Parameter.RefKind == RefKind.Out || parameter.Parameter.RefKind == RefKind.Ref:
                    symbol = parameter.Parameter;
                    break;
                default:
                    return;
            }

            if (SymbolIsLocalized(symbol))
            {
                Report(context, value, node => DiagnosticFor(symbol, node));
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
                            Report(context, fields.Value, node => DiagnosticFor(field, node));
                        }
                    }
                    break;
                case IPropertyInitializerOperation properties:
                    foreach (var property in properties.InitializedProperties)
                    {
                        if (SymbolIsLocalized(property))
                        {
                            Report(context, properties.Value, node => DiagnosticFor(property, node));
                        }
                    }
                    break;
                case IParameterInitializerOperation parameter:
                    if (SymbolIsLocalized(parameter.Parameter))
                    {
                        Report(context, parameter.Value, node => DiagnosticFor(parameter.Parameter, node));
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
        private static void Report(OperationAnalysisContext context, IOperation value, Func<SyntaxNode, Diagnostic> diagnostic)
        {
            foreach (var node in Unlocalized(value, context.CancellationToken))
            {
                context.ReportDiagnostic(diagnostic(node));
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
                    if (IsLocalizationError(semanticModel, conditional.WhenTrue, cancellationToken, visited))
                    {
                        yield return conditional.WhenTrue;
                    }
                    if (IsLocalizationError(semanticModel, conditional.WhenFalse, cancellationToken, visited))
                    {
                        yield return conditional.WhenFalse;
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
                // an array's or a collection's elements are each a text: the raw one lights up, not the lot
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

        /// <summary>Determine whether <paramref name="symbol"/> is marked <c>[Localized]</c>.</summary>
        private static bool SymbolIsLocalized(ISymbol symbol)
        {
            return ContainsLocalizedAttribute(symbol.GetAttributes());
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
                // string.Empty is no text, as "" is
                case MemberAccessExpressionSyntax empty
                        when empty.Name.Identifier.ValueText == "Empty"
                        && semanticModel.GetSymbolInfo(empty, cancellationToken).Symbol is IFieldSymbol field
                        && field.ContainingType.SpecialType == SpecialType.System_String:
                    return false;
                case MemberAccessExpressionSyntax memberAccess:
                    return IsLocalizationError(semanticModel, memberAccess.Name, cancellationToken, visited);
                case ElementAccessExpressionSyntax elementAccess:
                    {
                        if (!(semanticModel.GetSymbolInfo(elementAccess, cancellationToken).Symbol is ISymbol symbol))
                        {
                            return true;
                        }

                        return !SymbolIsLocalized(symbol);
                    }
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

                        return !MethodReturnsLocalized(symbol.ReducedFrom ?? symbol);
                    }
                case ConditionalAccessExpressionSyntax conditional:
                    return IsLocalizationError(semanticModel, conditional.WhenNotNull, cancellationToken, visited);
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

            var sources = GetLocalValueExpressions(local, semanticModel, cancellationToken);
            if (sources.Count == 0)
            {
                // No visible initializer or assignment to inspect — can't prove it's localized.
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

        /// <summary>The declarator initializer and every simple-assignment right-hand side for the local.</summary>
        private static List<ExpressionSyntax> GetLocalValueExpressions(
                ILocalSymbol local,
                SemanticModel semanticModel,
                CancellationToken cancellationToken)
        {
            var results = new List<ExpressionSyntax>();
            BlockSyntax scope = null;

            foreach (var reference in local.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax(cancellationToken) is VariableDeclaratorSyntax declarator)
                {
                    if (declarator.Initializer != null)
                    {
                        results.Add(declarator.Initializer.Value);
                    }
                    if (scope is null)
                    {
                        scope = declarator.FirstAncestorOrSelf<BlockSyntax>();
                    }
                }
            }

            if (scope != null)
            {
                foreach (var assignment in scope.DescendantNodes().OfType<AssignmentExpressionSyntax>())
                {
                    if (!assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
                    {
                        continue;
                    }
                    var target = semanticModel.GetSymbolInfo(assignment.Left, cancellationToken).Symbol;
                    if (target != null && SymbolEqualityComparer.Default.Equals(target, local))
                    {
                        results.Add(assignment.Right);
                    }
                }
            }

            return results;
        }

        private static string GetArgumentName(IParameterSymbol parameterSymbol)
        {
            return OrQuestionMark(parameterSymbol.Name);
        }
        private static string GetMethodName(IMethodSymbol methodSymbol)
        {
            return OrQuestionMark(methodSymbol.Name);
        }
        private static string OrQuestionMark(string text)
        {
            if (string.IsNullOrEmpty(text)) return "??";
            return text;
        }
    }
}
