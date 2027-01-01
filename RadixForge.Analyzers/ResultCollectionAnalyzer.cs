// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace RadixForge.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ResultCollectionAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Copy = new(
        "RF0001", "Choose the final result collection",
        "Use {0}<{1}> directly instead of copying the new list. Preserve any custom comparer in the collection factory.",
        "Usage", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor Fill = new(
        "RF0002", "Choose the returned collection at the query",
        "Use {0}<{1}> to fill the returned collection directly. Preserve any custom comparer in the collection factory.",
        "Usage", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Copy, Fill];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var radix = start.Compilation.GetTypeByMetadataName("RadixForge.RadixIndex`2");
            var gram = start.Compilation.GetTypeByMetadataName("RadixForge.AdaptiveGramIndex`1");
            if (radix is null && gram is null) return;

            var list = start.Compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
            var set = start.Compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1");
            var linq = start.Compilation.GetTypeByMetadataName("System.Linq.Enumerable");
            start.RegisterOperationAction(ctx =>
            {
                var call = (IInvocationOperation)ctx.Operation;
                var method = call.TargetMethod;
                if (method.Name is not ("FindByPrefix" or "FindExact" or "FindInRange" or "FindContaining"
                    or "VisitByPrefix" or "VisitExact" or "VisitInRange" or "VisitContaining")) return;

                var owner = method.ContainingType;
                if (!Same(owner.OriginalDefinition, radix) && !Same(owner.OriginalDefinition, gram)) return;
                var item = owner.TypeArguments[owner.TypeArguments.Length - 1];
                bool visit = method.Name[0] == 'V';
                var destination = visit ? ReturnedCollection(call) : CopiedList(call, list, linq);
                if (destination is null || (!Same(destination.OriginalDefinition, list)
                    && !Same(destination.OriginalDefinition, set)) || !Same(destination.TypeArguments[0], item)) return;

                ctx.ReportDiagnostic(Diagnostic.Create(visit ? Fill : Copy, call.Syntax.GetLocation(),
                    visit ? "Find" + method.Name.Substring(5) : method.Name,
                    destination.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
            }, OperationKind.Invocation);
        });
    }

    private static bool Same(ISymbol? left, ISymbol? right)
        => SymbolEqualityComparer.Default.Equals(left, right);

    // Restrict this to a fresh list. Copying a set after it applied its own
    // equality, transforming the items or taking a subsequence can be intentional.
    private static INamedTypeSymbol? CopiedList(
        IInvocationOperation call, INamedTypeSymbol? list, INamedTypeSymbol? linq)
    {
        if (!Same(call.Type?.OriginalDefinition, list)) return null;
        foreach (var arg in call.Arguments)
        {
            if (arg.Parameter?.Name == "collectionFactory") return null;
        }

        IOperation value = call;
        while (value.Parent is IConversionOperation { IsImplicit: true } conversion) value = conversion;
        if (value.Parent is not IArgumentOperation { Parameter.Ordinal: 0 } first) return null;
        return first.Parent switch
        {
            IObjectCreationOperation creation => creation.Type as INamedTypeSymbol,
            IInvocationOperation outer when outer.TargetMethod.Name is "ToHashSet" or "ToList"
                && Same(outer.TargetMethod.ContainingType, linq) => outer.Type as INamedTypeSymbol,
            _ => null
        };
    }

    // Only a fresh empty collection, one identity Add and an immediate return.
    // Projections, reused buffers, side effects and genuine visitors are valid.
    private static INamedTypeSymbol? ReturnedCollection(IInvocationOperation call)
    {
        if (call.Parent is not IExpressionStatementOperation { Parent: IBlockOperation block } statement)
            return null;
        var i = block.Operations.IndexOf(statement);
        if (i < 1 || i + 1 >= block.Operations.Length
            || block.Operations[i - 1] is not IVariableDeclarationGroupOperation
            { Declarations.Length: 1 } group
            || group.Declarations[0].Declarators.Length != 1) return null;
        var local = group.Declarations[0].Declarators[0];
        if (local.Initializer?.Value is not IObjectCreationOperation { Initializer: null } creation
            || block.Operations[i + 1] is not IReturnOperation returned)
            return null;
        foreach (var arg in creation.Arguments)
        {
            if (arg.Parameter?.Name == "collection") return null;
        }

        var result = returned.ReturnedValue;
        if (result is IConversionOperation { IsImplicit: true } conversion) result = conversion.Operand;
        if (result is not ILocalReferenceOperation output || !Same(output.Local, local.Symbol)) return null;
        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter?.Name != "visitor"
                || argument.Value is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }
                || lambda.Symbol.Parameters.Length != 1) continue;
            var statements = lambda.Body.Operations;
            if (statements.Length is < 1 or > 2 || (statements.Length == 2 && statements[1] is not IReturnOperation { IsImplicit: true }))
                return null;
            if (statements[0] is IExpressionStatementOperation
                {
                    Operation: IInvocationOperation
                    {
                        TargetMethod.Name: "Add", Instance: ILocalReferenceOperation receiver,
                        Arguments.Length: 1
                    } add
                }
                && add.Arguments[0].Value is IParameterReferenceOperation input
                && Same(receiver.Local, local.Symbol) && Same(input.Parameter, lambda.Symbol.Parameters[0]))
                return creation.Type as INamedTypeSymbol;
        }

        return null;
    }
}
