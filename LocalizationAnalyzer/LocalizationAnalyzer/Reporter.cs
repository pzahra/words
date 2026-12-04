using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace LocalizationAnalyzer
{
    /// <summary>
    /// Where a check reports: an operation's context, or a syntax node's for what the compiler
    /// hands no operation action (<see cref="LocalSignature"/>).
    /// </summary>
    internal readonly struct Reporter
    {
        private readonly OperationAnalysisContext operation;
        private readonly SyntaxNodeAnalysisContext node;
        private readonly bool isNode;

        public Reporter(OperationAnalysisContext context)
        {
            operation = context;
            node = default;
            isNode = false;
        }

        public Reporter(SyntaxNodeAnalysisContext context)
        {
            operation = default;
            node = context;
            isNode = true;
        }

        public Compilation Compilation => isNode ? node.Compilation : operation.Compilation;

        public CancellationToken CancellationToken => isNode ? node.CancellationToken : operation.CancellationToken;

        public void Report(Diagnostic diagnostic)
        {
            if (isNode)
            {
                node.ReportDiagnostic(diagnostic);
            }
            else
            {
                operation.ReportDiagnostic(diagnostic);
            }
        }
    }

    /// <summary>
    /// What a local function or a lambda declares beside its body: its attributes, its
    /// parameters' and their defaults. The compiler runs operation actions over a member's
    /// attributes and defaults and over the body these sit in, but not over these, so the rules
    /// read them off the syntax.
    /// </summary>
    internal static class LocalSignature
    {
        /// <summary>The syntax kinds that declare one.</summary>
        public static readonly SyntaxKind[] Kinds = { SyntaxKind.LocalFunctionStatement, SyntaxKind.ParenthesizedLambdaExpression };

        /// <summary>Each attribute on the function, its type parameters and its parameters.</summary>
        public static IEnumerable<AttributeSyntax> Attributes(SyntaxNode function)
        {
            var lists = new List<AttributeListSyntax>();
            switch (function)
            {
                case LocalFunctionStatementSyntax local:
                    lists.AddRange(local.AttributeLists);
                    if (local.TypeParameterList != null)
                    {
                        foreach (var type in local.TypeParameterList.Parameters)
                        {
                            lists.AddRange(type.AttributeLists);
                        }
                    }
                    break;
                case ParenthesizedLambdaExpressionSyntax lambda:
                    lists.AddRange(lambda.AttributeLists);
                    break;
            }
            foreach (var parameter in Parameters(function))
            {
                lists.AddRange(parameter.AttributeLists);
            }

            foreach (var list in lists)
            {
                foreach (var attribute in list.Attributes)
                {
                    yield return attribute;
                }
            }
        }

        /// <summary>The function's parameters, as written.</summary>
        public static SeparatedSyntaxList<ParameterSyntax> Parameters(SyntaxNode function)
        {
            switch (function)
            {
                case LocalFunctionStatementSyntax local:
                    return local.ParameterList.Parameters;
                case ParenthesizedLambdaExpressionSyntax lambda:
                    return lambda.ParameterList.Parameters;
                default:
                    return default;
            }
        }
    }

    /// <summary>
    /// A record's constructor parameter and the property of its name and type are one member to
    /// whoever writes <c>record Item([WordsKey] string Key)</c>, though the attribute lands on
    /// the parameter alone, and on the property alone when written <c>[property: WordsKey]</c>.
    /// The rules read a mark on any of them as a mark on all: the property, wherever up the
    /// record's bases it is declared, and each constructor parameter of its type that names it.
    /// </summary>
    internal static class RecordMarks
    {
        /// <summary>The symbols that are one member with <paramref name="symbol"/>; none for what is no record's.</summary>
        public static IEnumerable<ISymbol> Group(ISymbol symbol)
        {
            IPropertySymbol property = null;
            switch (symbol)
            {
                case IPropertySymbol own when IsRecordProperty(own):
                    property = own;
                    break;
                case IParameterSymbol parameter
                        when parameter.ContainingSymbol is IMethodSymbol constructor
                        && constructor.MethodKind == MethodKind.Constructor
                        && constructor.ContainingType != null
                        && constructor.ContainingType.IsRecord:
                    for (var type = constructor.ContainingType; type != null && property is null; type = type.BaseType)
                    {
                        foreach (var member in type.GetMembers(parameter.Name))
                        {
                            if (member is IPropertySymbol named
                                    && IsRecordProperty(named)
                                    && SymbolEqualityComparer.Default.Equals(named.Type, parameter.Type))
                            {
                                property = named;
                                break;
                            }
                        }
                    }
                    break;
            }
            if (property is null)
            {
                yield break;
            }

            yield return property;
            foreach (var constructor in property.ContainingType.InstanceConstructors)
            {
                foreach (var parameter in constructor.Parameters)
                {
                    if (parameter.Name == property.Name && SymbolEqualityComparer.Default.Equals(parameter.Type, property.Type))
                    {
                        yield return parameter;
                    }
                }
            }
        }

        private static bool IsRecordProperty(IPropertySymbol property)
            => !property.IsIndexer && !property.IsStatic && property.ContainingType != null && property.ContainingType.IsRecord;
    }
}
