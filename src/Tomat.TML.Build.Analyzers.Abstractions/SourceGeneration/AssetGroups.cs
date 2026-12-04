using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Tomat.TML.Build.Analyzers.SourceGeneration;

internal sealed record AssetReferenceSource(string Text, ImmutableHashSet<string> Directories);

internal static class AssetGroups
{
    private const string attribute_name = "Tomat.TML.Build.AssetGroupAttribute";

#pragma warning disable RS2008
    private static readonly DiagnosticDescriptor invalid_directory = new(
        "TMLBUILD001", "Invalid asset group", "'{0}' must be a generated asset directory",
        "AssetReferences", DiagnosticSeverity.Error, isEnabledByDefault: true
    );

    private static readonly DiagnosticDescriptor name_conflict = new(
        "TMLBUILD002", "Asset group name conflict", "Cannot expose '{0}' because '{1}' already exists in this namespace",
        "AssetReferences", DiagnosticSeverity.Error, isEnabledByDefault: true
    );

#pragma warning restore RS2008

    public static void Register(
        IncrementalGeneratorInitializationContext context,
        IncrementalValueProvider<AssetReferenceSource> assets
    )
    {
        var markers = context.SyntaxProvider.ForAttributeWithMetadataName(
            attribute_name,
            static (node, _) => node is TypeDeclarationSyntax,
            static (ctx, _) => (TypeDeclarationSyntax)ctx.TargetNode
        ).Collect();

        var assetSources = assets.Combine(context.ParseOptionsProvider)
            .Combine(markers.Select(static (items, _) => !items.IsEmpty))
            .Select(static (input, token) =>
            {
                var ((source, options), hasGroups) = input;
                var tree = hasGroups
                    ? CSharpSyntaxTree.ParseText(source.Text, (CSharpParseOptions)options, encoding: Encoding.UTF8, cancellationToken: token)
                    : null;
                return (source, tree);
            });

        var binding = markers.Combine(context.CompilationProvider).Select(static (input, _) =>
            (input.Left, input.Left.IsEmpty ? null : input.Right));
        context.RegisterSourceOutput(assetSources.Combine(binding), static (ctx, input) =>
        {
            var ((source, tree), (declarations, compilation)) = input;
            if (compilation is null || tree is null)
            {
                ctx.AddSource("AssetReferences.g.cs", source.Text);
                return;
            }

            Generate(ctx, source, tree, declarations, compilation);
        });
    }

    private static void Generate(
        SourceProductionContext context,
        AssetReferenceSource assets,
        SyntaxTree tree,
        ImmutableArray<TypeDeclarationSyntax> markers,
        Compilation compilation
    )
    {
        var token = context.CancellationToken;


        compilation = compilation.AddSyntaxTrees(tree);
        var baseModifiers = new HashSet<TextSpan>();
        var exports = new Dictionary<(string Namespace, string Name), string>();
        foreach (var (directory, ns, location) in ResolveDirectories(context, assets, tree, markers, compilation))
        {
            var namespaceName = ns.IsGlobalNamespace ? "" : ns.ToDisplayString();
            foreach (var child in directory.GetTypeMembers())
            {
                token.ThrowIfCancellationRequested();
                var declaration = child.DeclaringSyntaxReferences.FirstOrDefault(r => r.SyntaxTree == tree);
                if (declaration?.GetSyntax(token) is not ClassDeclarationSyntax type)
                {
                    continue;
                }

                var target = child.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var key = (namespaceName, child.Name);
                if (exports.TryGetValue(key, out var previous))
                {
                    if (previous != target)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(name_conflict, location, target, child.Name));
                    }
                    continue;
                }

                if (ns.GetMembers(child.Name).Any())
                {
                    context.ReportDiagnostic(Diagnostic.Create(name_conflict, location, target, child.Name));
                    continue;
                }

                exports.Add(key, target);
                // leech off of existing infrastructure
                var modifier = type.Modifiers.First(m => m.IsKind(SyntaxKind.StaticKeyword));
                baseModifiers.Add(modifier.Span);
            }
        }

        var changes = baseModifiers.OrderBy(span => span.Start).Select(span => new TextChange(span, "abstract"));
        context.AddSource("AssetReferences.g.cs", tree.GetText(token).WithChanges(changes));
        context.AddSource("AssetGroups.g.cs", GenerateGroupTypes(exports));
    }

    private static IEnumerable<(INamedTypeSymbol Directory, INamespaceSymbol Namespace, Location Location)> ResolveDirectories(
        SourceProductionContext context,
        AssetReferenceSource assets,
        SyntaxTree tree,
        ImmutableArray<TypeDeclarationSyntax> markers,
        Compilation compilation
    )
    {
        var token = context.CancellationToken;
        var attributeType = compilation.GetTypeByMetadataName(attribute_name);

        foreach (var marker in markers)
        {
            var model = compilation.GetSemanticModel(marker.SyntaxTree);
            var symbol = model.GetDeclaredSymbol(marker, token)!;
            var ns = symbol.ContainingNamespace;
            foreach (var attribute in symbol.GetAttributes())
            {
                if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType) ||
                    attribute.ApplicationSyntaxReference is not { } syntax || syntax.SyntaxTree != marker.SyntaxTree ||
                    !marker.Span.Contains(syntax.Span) || attribute.ConstructorArguments.Length != 1)
                {
                    continue;
                }

                var directory = attribute.ConstructorArguments[0].Value as INamedTypeSymbol;
                // another asset generator may own this particular directory
                if (directory?.TypeKind == TypeKind.Error)
                {
                    continue;
                }

                var location = syntax.GetSyntax(token).GetLocation();
                var fullName = directory?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (directory is null || fullName is null || !assets.Directories.Contains(fullName) ||
                    !directory.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == tree))
                {
                    context.ReportDiagnostic(Diagnostic.Create(invalid_directory, location, directory?.ToDisplayString() ?? "argument"));
                    continue;
                }

                yield return (directory, ns, location);
            }
        }
    }

    private static string GenerateGroupTypes(Dictionary<(string Namespace, string Name), string> exports)
    {
        var groups = new StringBuilder("#pragma warning disable CS8981\n");
        foreach (var group in exports.GroupBy(pair => pair.Key.Namespace))
        {
            var indent = "";
            if (group.Key.Length > 0)
            {
                groups.AppendLine($"namespace {group.Key}").AppendLine("{");
                indent = "    ";
            }
            foreach (var pair in group)
            {
                groups.AppendLine($"{indent}[global::Tomat.TML.Build.AssetGroupReferenceAttribute]");
                groups.AppendLine($"{indent}internal abstract partial class {pair.Key.Name} : {pair.Value} {{ }}");
            }
            if (group.Key.Length > 0)
            {
                groups.AppendLine("}");
            }
        }
        return groups.ToString();
    }
}
