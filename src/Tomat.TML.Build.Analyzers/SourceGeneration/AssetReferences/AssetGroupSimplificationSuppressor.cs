using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Tomat.TML.Build.Analyzers.SourceGeneration;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AssetGroupSimplificationSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor use_group_name = new(
        "TMLBUILDSPR001", "IDE0002", "The asset group provides the intended short name"
    );

    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } = ImmutableArray.Create(use_group_name);

    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        var marker = context.Compilation.GetTypeByMetadataName("Tomat.TML.Build.AssetGroupReferenceAttribute");
        if (marker is null)
        {
            return;
        }

        foreach (var diagnostic in context.ReportedDiagnostics)
        {
            var location = diagnostic.Location;
            if (location.SourceTree is not { } tree)
            {
                continue;
            }

            var token = context.CancellationToken;
            var receiver = tree.GetRoot(token).FindNode(location.SourceSpan, getInnermostNodeForTie: true);
            if (receiver.Parent is not MemberAccessExpressionSyntax access || access.Expression != receiver)
            {
                continue;
            }

            var model = context.GetSemanticModel(tree);
            if (model.GetSymbolInfo(receiver, token).Symbol is INamedTypeSymbol type &&
                type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker)))
            {
                context.ReportSuppression(Suppression.Create(use_group_name, diagnostic));
            }
        }
    }
}
