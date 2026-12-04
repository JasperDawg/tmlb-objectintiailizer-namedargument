using Microsoft.CodeAnalysis;

namespace Tomat.TML.Build.Analyzers.SourceGeneration;

[Generator]
public sealed class AssetReferencesStubGenerator : IIncrementalGenerator
{
    void IIncrementalGenerator.Initialize(
        IncrementalGeneratorInitializationContext context
    )
    {
        context.RegisterPostInitializationOutput(static ctx => ctx.AddSource(
            "AssetGroupAttribute.g.cs",
            """
            global using global::Tomat.TML.Build;

            namespace Tomat.TML.Build;

            [global::System.AttributeUsage(global::System.AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
            internal sealed class AssetGroupAttribute : global::System.Attribute
            {
                public AssetGroupAttribute(global::System.Type directory) { }
            }

            [global::System.AttributeUsage(global::System.AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
            internal sealed class AssetGroupReferenceAttribute : global::System.Attribute { }
            """
        ));

        var rootNamespaceProvider = AdditionalValueProviders.GetRootNamespaceOrAssemblyName(
            context.AnalyzerConfigOptionsProvider,
            context.CompilationProvider
        );

        context.RegisterSourceOutput(
            rootNamespaceProvider,
            (ctx, rootNamespace) =>
            {
                ctx.AddSource(
                    "AssetReferences.g.cs",
                    GenerateStub(rootNamespace)
                );
            }
        );
    }

    private static string GenerateStub(string rootNamespace)
    {
        return
            $"""
             #nullable enable
             #pragma warning disable CS8981

             global using static {rootNamespace}.Core.AssetReferences;

             namespace {rootNamespace}.Core;

             // ReSharper disable InconsistentNaming
             [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]
             internal static partial class AssetReferences;
             """;
    }
}
