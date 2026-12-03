using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GoldMeridian.PaintLabel;
using GoldMeridian.PaintLabel.IO;
using Microsoft.CodeAnalysis.CSharp;

namespace Tomat.TML.Build.Analyzers.SourceGeneration;

internal sealed class EffectGenerator : IAssetGenerator
{
    public readonly record struct ShaderVariableDescription(
        string BaseType,
        string[] VectorTypes,
        string? LargeMatrixType,
        string[] Errors,
        string[] Warnings
    )
    {
        public ShaderParameterDefinition GetDefForTypeInfo(SymbolTypeInfo typeInfo)
        {
            var errors = Errors.ToList();
            var warnings = Warnings.ToList();
            var def = new ShaderParameterDefinition(
                DotNetType: "object?",
                RealType: typeInfo.ToString(),
                IsArray: typeInfo.Elements > 1,
                Errors: errors,
                Warnings: warnings
            );

            switch (typeInfo.ParameterClass)
            {
                case SymbolClass.Object or SymbolClass.Scalar:
                    return def with { DotNetType = BaseType };

                case SymbolClass.Vector:
                    if (VectorTypes.Length >= typeInfo.Columns)
                    {
                        return def with { DotNetType = VectorTypes[typeInfo.Columns - 1] };
                    }

                    errors.Add($"Generator does not support vector of size '{typeInfo.Columns}' for type '{def.RealType}'");
                    return def;

                case SymbolClass.MatrixRows or SymbolClass.MatrixColumns:
                    if (LargeMatrixType is not null)
                    {
                        return def with { DotNetType = LargeMatrixType };
                    }

                    // errors.Add($"Generator does not support matrix of dimensions '{typeInfo.Rows}x{typeInfo.Columns}' for type '{def.RealType}'");
                    errors.Add($"Generator does not support 4x4 matrix (satisfies '{typeInfo.Rows}x{typeInfo.Columns}') for type '{def.RealType}'");
                    return def;

                // ReSharper disable once RedundantSwitchExpressionArms
                case SymbolClass.Struct:
                    errors.Add("Generator does not support struct uniforms");
                    return def;

                default:
                    errors.Add($"Generator does not know how to handle object kind: {typeInfo.ParameterClass}");
                    return def;
            }
        }
    }

    public readonly record struct ShaderParameterDefinition(
        string DotNetType,
        string RealType,
        bool IsArray,
        List<string> Errors,
        List<string> Warnings
    );

    private static readonly Dictionary<SymbolType, ShaderVariableDescription> uniform_types = new()
    {
        [SymbolType.Void] = new ShaderVariableDescription(
            BaseType: "HlslVoid",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: ["'void' is not supported, a stub uniform has been generated which will not be applied to the shader"]
        ),

        [SymbolType.Bool] = new ShaderVariableDescription(
            BaseType: "bool",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Int] = new ShaderVariableDescription(
            BaseType: "int",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Float] = new ShaderVariableDescription(
            BaseType: "float",
            VectorTypes:
            [
                "float",
                "Microsoft.Xna.Framework.Vector2",
                "Microsoft.Xna.Framework.Vector3",
                "Microsoft.Xna.Framework.Vector4",
            ],
            LargeMatrixType: "Microsoft.Xna.Framework.Matrix",
            Errors: [],
            Warnings: []
        ),

        [SymbolType.String] = new ShaderVariableDescription(
            BaseType: "HlslString",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: ["'string' is not supported, a stub uniform has been generated which will not be applied to the shader"]
        ),

        [SymbolType.Texture] = new ShaderVariableDescription(
            BaseType: "Microsoft.Xna.Framework.Graphics.Texture?",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Texture1D] = new ShaderVariableDescription(
            BaseType: "Microsoft.Xna.Framework.Graphics.Texture?",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Texture2D] = new ShaderVariableDescription(
            BaseType: "Microsoft.Xna.Framework.Graphics.Texture2D?",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Texture3D] = new ShaderVariableDescription(
            BaseType: "Microsoft.Xna.Framework.Graphics.Texture3D?",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.TextureCube] = new ShaderVariableDescription(
            BaseType: "Microsoft.Xna.Framework.Graphics.TextureCube?",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Sampler] = new ShaderVariableDescription(
            BaseType: "HlslSampler",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Sampler1D] = new ShaderVariableDescription(
            BaseType: "HlslSampler1D",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Sampler2D] = new ShaderVariableDescription(
            BaseType: "HlslSampler2D",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.Sampler3D] = new ShaderVariableDescription(
            BaseType: "HlslSampler3D",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),

        [SymbolType.SamplerCube] = new ShaderVariableDescription(
            BaseType: "HlslSamplerCube",
            VectorTypes: [],
            LargeMatrixType: null,
            Errors: [],
            Warnings: []
        ),
    };

    public bool PermitsVariant(string path)
    {
        return false;
    }

    public bool Eligible(AssetPath path)
    {
        // TODO: Support XNB again.
        return path.RelativeOrFullPath.EndsWith(".fxc");
        // || path.RelativeOrFullPath.EndsWith(".xnb");
    }

    public string GenerateCode(string assemblyName, AssetFile asset, string indent)
    {
        const string type = "Microsoft.Xna.Framework.Graphics.Effect";

        var sb = new StringBuilder();

#pragma warning disable RS1035
        Effect effect;
        try
        {
            using var fs = File.OpenRead(asset.Path.FullPath);
            using var reader = new BinaryReader(fs);
            effect = EffectReader.ReadEffect(reader);
        }
        catch (Exception e)
        {
            return $"{indent}#error Failed to parse effect file \"{asset.Path.FullPath}\": {e.Message}";
        }
#pragma warning restore RS1035

        /*
        if (effect.HasErrors)
        {
            sb.AppendLine($"{indent}#error Encountered errors parsing effect file \"{asset.Path.FullPath}\":");

            foreach (var error in effect.Errors)
            {
                sb.AppendLine($"{indent}#error {error.Message}");
            }
        }
        */

        sb.AppendLine($"{indent}[global::System.Runtime.CompilerServices.CompilerGeneratedAttribute]");
        sb.AppendLine($"{indent}public sealed partial class Parameters : IShaderParameters");
        sb.AppendLine($"{indent}{{");

        var samplersWithRegisters = new HashSet<string>();
        var texturesWithRegisters = new HashSet<string>();
        var arguments = new List<(string Name, string Type)>();
        var usedNames = new HashSet<string>(effect.Parameters.Select(p => p.Value.Name!));
        var flags = new Dictionary<string, string>();

        foreach (var param in effect.Parameters)
        {
            var parameterDef = GetShaderParameterDefinition(param.Value.Type);

            foreach (var warning in parameterDef.Warnings)
            {
                sb.AppendLine($"{indent}    #warning {warning}");
            }

            foreach (var error in parameterDef.Errors)
            {
                sb.AppendLine($"{indent}    #error {error}");
            }

            var typeToUse = parameterDef.DotNetType;
            if (parameterDef.IsArray)
            {
                typeToUse += "[]?";
            }

            if (typeToUse.StartsWith("HlslSampler"))
            {
                samplersWithRegisters.Add(param.Value.Name!);
            }
            else if (typeToUse.StartsWith("Microsoft.Xna.Framework.Graphics.Texture"))
            {
                texturesWithRegisters.Add(param.Value.Name!);
            }

            if (parameterDef.Errors.Count == 0 && parameterDef.Warnings.Count == 0 &&
                !param.Annotations.Any(IsExpressionAnnotation))
            {
                var name = param.Value.Name!;
                arguments.Add((name, typeToUse));
                flags.Add(name, ReserveName("set_" + name, usedNames));
            }

            sb.AppendLine($"{indent}    [OriginalHlslType(\"{parameterDef.RealType}\")]");
            sb.AppendLine($"{indent}    public {typeToUse} @{param.Value.Name} {{ get; set; }}");
            sb.AppendLine();
        }

        sb.AppendLine();
        sb.AppendLine($"{indent}    private static readonly global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.Dictionary<string, int>> register_map = new()");
        sb.AppendLine($"{indent}    {{");

        foreach (var technique in effect.Techniques)
        {
            var registersPerPass = new Dictionary<string, Dictionary<string, int>>();

            foreach (var pass in technique.Passes)
            {
                if (pass.Name is null)
                {
                    continue;
                }

                if (!registersPerPass.TryGetValue(pass.Name, out var passRegisters))
                {
                    registersPerPass[pass.Name] = passRegisters = [];
                }

                var shaders = pass.States.Where(x => x.Type is RenderStateType.PixelShader or RenderStateType.VertexShader);
                foreach (var shader in shaders)
                {
                    if (!shader.Value.Values.TryGetArray<int>(out var ints))
                    {
                        continue;
                    }

                    try
                    {
                        var obj = effect.Objects[ints[0]];
                        if (obj.Type is not SymbolType.PixelShader and not SymbolType.VertexShader)
                        {
                            continue;
                        }

                        if (!obj.TryGetShader(out var objShader))
                        {
                            continue;
                        }

                        foreach (var constant in objShader.Value.Constants)
                        {
                            if (constant.Name is null)
                            {
                                continue;
                            }

                            passRegisters[constant.Name] = constant.RegIndex;
                        }
                    }
                    catch
                    {
                        // TODO: error handling perhaps
                        continue;
                    }
                }
            }

            foreach (var kvp in registersPerPass)
            {
                var passName = kvp.Key;
                var registerMap = kvp.Value;

                sb.AppendLine($"{indent}        [{SymbolDisplay.FormatLiteral(passName, true)}] = new()");
                sb.AppendLine($"{indent}        {{");

                foreach (var kvp2 in registerMap)
                {
                    var uniformName = kvp2.Key;
                    var register = kvp2.Value;

                    sb.AppendLine($"{indent}            [\"{uniformName}\"] = {register},");
                }

                sb.AppendLine($"{indent}        }},");
            }
        }

        sb.AppendLine($"{indent}    }};");
        sb.AppendLine();

        const string bindingParameters = "Microsoft.Xna.Framework.Graphics.EffectParameterCollection parameters, string passName";
        sb.AppendLine($"{indent}    public void Apply({bindingParameters})");
        if (arguments.Count > 0)
        {
            var allArguments = string.Join(", ", arguments.Select(a => $"{flags[a.Name]}: true"));
            sb.AppendLine($"{indent}        => Apply(parameters, passName, {allArguments});");
            sb.AppendLine();

            var flagParameters = string.Join(", ", arguments.Select(a => $"bool {flags[a.Name]}"));
            sb.AppendLine($"{indent}    internal void Apply({bindingParameters}, {flagParameters})");
        }

        sb.AppendLine($"{indent}    {{");
        foreach (var param in effect.Parameters)
        {
            var hadExpression = false;
            foreach (var annotation in param.Annotations)
            {
                var value = annotation.Value;

                if (!IsExpressionAnnotation(annotation))
                {
                    continue;
                }

                if (!value.Values.TryGetArray<int>(out var ints))
                {
                    sb.AppendLine($"{indent}        #error Parameter '{param.Value.Name}' has 'csharpExpression' annotation but could not get array with index");
                    continue;
                }

                if (ints.Length < 1)
                {
                    sb.AppendLine($"{indent}        #error Parameter '{param.Value.Name}' has 'csharpExpression' annotation but array has no elements");
                    continue;
                }

                var objIndex = ints[0];
                if (objIndex >= effect.Objects.Length)
                {
                    sb.AppendLine($"{indent}        #error Parameter '{param.Value.Name}' has 'csharpExpression' annotation has object index '{objIndex}' but it's out of bounds of effect objects array ({effect.Objects.Length} elements)");
                    continue;
                }

                var obj = effect.Objects[objIndex];
                if (obj.Type != SymbolType.String || obj.Value is not EffectString { String: { } expression })
                {
                    sb.AppendLine($"{indent}        #error Parameter '{param.Value.Name}' has 'csharpExpression' annotation has object index '{objIndex}' that is not string: {obj} {obj.Value}");
                    continue;
                }

                sb.AppendLine($"{indent}        parameters[\"{param.Value.Name}\"]?.SetValue({expression});");
                hadExpression = true;
            }

            if (hadExpression)
            {
                continue;
            }

            if (flags.TryGetValue(param.Value.Name!, out var flag))
            {
                sb.AppendLine($"{indent}        if ({flag})");
            }

            if (samplersWithRegisters.Contains(param.Value.Name!))
            {
                sb.AppendLine($"{indent}        {{");
                sb.AppendLine($"{indent}            if (register_map.TryGetValue(passName, out var passRegisters) && passRegisters.TryGetValue(\"{param.Value.Name}\", out var register))");
                sb.AppendLine($"{indent}            {{");
                sb.AppendLine($"{indent}                if (this.@{param.Value.Name}.Texture is not null)");
                sb.AppendLine($"{indent}                {{");
                sb.AppendLine($"{indent}                    global::Terraria.Main.graphics.GraphicsDevice.Textures[register] = this.@{param.Value.Name}.Texture;");
                sb.AppendLine($"{indent}                }}");
                sb.AppendLine();
                sb.AppendLine($"{indent}                if (this.@{param.Value.Name}.Sampler is not null)");
                sb.AppendLine($"{indent}                {{");
                sb.AppendLine($"{indent}                    global::Terraria.Main.graphics.GraphicsDevice.SamplerStates[register] = this.@{param.Value.Name}.Sampler;");
                sb.AppendLine($"{indent}                }}");
                sb.AppendLine($"{indent}            }}");
                sb.AppendLine($"{indent}        }}");
            }
            else if (texturesWithRegisters.Contains(param.Value.Name!))
            {
                sb.AppendLine($"{indent}        {{");
                sb.AppendLine($"{indent}            if (register_map.TryGetValue(passName, out var passRegisters) && passRegisters.TryGetValue(\"{param.Value.Name}\", out var register))");
                sb.AppendLine($"{indent}            {{");
                sb.AppendLine($"{indent}                global::Terraria.Main.graphics.GraphicsDevice.Textures[register] = this.@{param.Value.Name};");
                sb.AppendLine($"{indent}            }}");
                sb.AppendLine($"{indent}            else");
                sb.AppendLine($"{indent}            {{");
                sb.AppendLine($"{indent}                parameters[\"{param.Value.Name}\"]?.SetValue(this.@{param.Value.Name});");
                sb.AppendLine($"{indent}            }}");
                sb.AppendLine($"{indent}        }}");
            }
            else
            {
                sb.AppendLine($"{indent}        {{");
                sb.AppendLine($"{indent}            parameters[\"{param.Value.Name}\"]?.SetValue(this.@{param.Value.Name});");
                sb.AppendLine($"{indent}        }}");
            }
        }

        sb.AppendLine($"{indent}    }}");

        sb.AppendLine($"{indent}}}");
        sb.AppendLine();
        sb.AppendLine($"{indent}public const string KEY = \"{assemblyName}/{Path.ChangeExtension(asset.Path.RelativeOrFullPath.Replace('\\', '/'), null)}\";");
        sb.AppendLine();
        usedNames.Add(NameSanitizer.ToValidIdentifier(asset.Name));
        var lazy = ReserveName("lazy", usedNames);
        sb.AppendLine($"{indent}public static ReLogic.Content.Asset<{type}> Asset => {lazy}.Value;");
        sb.AppendLine();
        sb.AppendLine($"{indent}private static readonly System.Lazy<ReLogic.Content.Asset<{type}>> {lazy} = new(() => Terraria.ModLoader.ModContent.Request<{type}>(KEY, ReLogic.Content.AssetRequestMode.ImmediateLoad));");
        sb.AppendLine();

        var passNames = effect.Techniques.SelectMany(t => t.Passes)
                              .Select(p => p.Name ?? string.Empty).Distinct().ToArray();
        if (passNames.Length > 0)
        {
            var passType = ReserveName("Passes", usedNames);
            var members = new HashSet<string> { passType };
            var namedPasses = passNames.Where(name => name.Length > 0).Select(name =>
            {
                var identifier = SyntaxFacts.IsValidIdentifier(name) ? name : NameSanitizer.ToValidIdentifier(name);
                return (Name: name, Member: ReserveName(identifier, members));
            }).ToArray();
            var nameProperty = ReserveName("Name", members);

            sb.AppendLine($"{indent}public sealed class {passType}");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    internal string {nameProperty} {{ get; }}");
            sb.AppendLine($"{indent}    private {passType}(string name) => {nameProperty} = name;");
            foreach (var (name, member) in namedPasses)
            {
                sb.AppendLine($"{indent}    public static {passType} @{member} {{ get; }} = new({SymbolDisplay.FormatLiteral(name, true)});");
            }
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();

            AppendAssetApply(sb, indent, asset.Name, lazy, arguments, flags, usedNames, passType, nameProperty);
        }

        var factoryNames = new HashSet<string> { NameSanitizer.ToValidIdentifier(asset.Name) };
        foreach (var name in passNames)
        {
            var factory = "Create" + name;
            factory = ReserveName(SyntaxFacts.IsValidIdentifier(factory) ? factory : NameSanitizer.ToValidIdentifier(factory), factoryNames);
            sb.AppendLine($"{indent}public static WrapperShaderData<Parameters> {factory}()");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    return new WrapperShaderData<Parameters>(Asset, {SymbolDisplay.FormatLiteral(name, true)});");
            sb.AppendLine($"{indent}}}");
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendAssetApply(
        StringBuilder sb,
        string indent,
        string assetName,
        string lazy,
        List<(string Name, string Type)> arguments,
        Dictionary<string, string> flags,
        HashSet<string> usedNames,
        string passType,
        string nameProperty
    )
    {
        var values = ReserveName("applyParameters", usedNames);
        var shader = ReserveName("effect", usedNames);
        var passName = ReserveName("pass", usedNames);
        var pass = ReserveName("selectedPass", usedNames);
        var method = NameSanitizer.ToValidIdentifier(assetName) == "Apply" ? "ApplyFirstPass" : "Apply";
        if (arguments.Count > 0)
        {
            AppendInitializerApply(sb, indent, method, passName, passType, arguments, usedNames);
        }

        sb.AppendLine($"{indent}private static readonly Parameters {values} = new();");
        sb.AppendLine();
        var signature = string.Join(", ", arguments
            .Select(a => $"{a.Type.TrimEnd('?')}? @{a.Name} = null")
            .Append($"{passType}? {passName} = null"));
        sb.AppendLine($"{indent}public static void {method}({signature})");
        sb.AppendLine($"{indent}{{");
        sb.AppendLine($"{indent}    var {shader} = {lazy}.Value.Value;");
        sb.AppendLine($"{indent}    var {pass} = {passName} is null");
        sb.AppendLine($"{indent}        ? {shader}.CurrentTechnique.Passes[0]");
        sb.AppendLine($"{indent}        : {shader}.CurrentTechnique.Passes[{passName}.{nameProperty}] ?? throw new global::System.ArgumentException($\"The current technique has no pass named '{{{passName}.{nameProperty}}}'.\", nameof({passName}));");

        foreach (var (name, paramType) in arguments)
        {
            var value = paramType.EndsWith("?") ? $"@{name}" : $"@{name}.Value";
            sb.AppendLine($"{indent}    if (@{name} is not null)");
            sb.AppendLine($"{indent}    {{");
            sb.AppendLine($"{indent}        {values}.@{name} = {value};");
            sb.AppendLine($"{indent}    }}");
        }

        var supplied = string.Concat(arguments.Select(a => $", {flags[a.Name]}: @{a.Name} is not null"));
        sb.AppendLine($"{indent}    {values}.Apply({shader}.Parameters, {pass}.Name ?? string.Empty{supplied});");
        sb.AppendLine($"{indent}    {pass}.Apply();");
        sb.AppendLine($"{indent}}}");
        sb.AppendLine();
    }

    private static void AppendInitializerApply(
        StringBuilder sb,
        string indent,
        string method,
        string passName,
        string passType,
        List<(string Name, string Type)> arguments,
        HashSet<string> usedNames
    )
    {
        var optionsType = ReserveName("ApplyOptions", usedNames);
        var options = ReserveName("options", usedNames);
        var passProperty = ReserveName("Pass", usedNames);
        sb.AppendLine($"{indent}public readonly struct {optionsType}");
        sb.AppendLine($"{indent}{{");
        var forwarded = new List<string>();
        foreach (var (name, paramType) in arguments)
        {
            var (optionType, unwrap) = paramType switch
            {
                "Microsoft.Xna.Framework.Vector3" => ("HlslFloat3", "?.Value"),
                "Microsoft.Xna.Framework.Vector4" => ("HlslFloat4", "?.Value"),
                _ => (paramType, ""),
            };
            sb.AppendLine($"{indent}    public {optionType.TrimEnd('?')}? @{name} {{ get; init; }}");
            forwarded.Add($"@{name}: {options}.@{name}{unwrap}");
        }
        sb.AppendLine($"{indent}    public {passType}? {passProperty} {{ get; init; }}");
        sb.AppendLine($"{indent}}}");
        sb.AppendLine();

        forwarded.Add($"{passName}: {options}.{passProperty}");
        sb.AppendLine($"{indent}public static void {method}({optionsType} {options})");
        sb.AppendLine($"{indent}    => {method}({string.Join(", ", forwarded)});");
        sb.AppendLine();
    }

    private static bool IsExpressionAnnotation(EffectAnnotation annotation)
    {
        return string.Equals(annotation.Value.Name, "csharpExpression", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReserveName(string name, HashSet<string> usedNames)
    {
        while (!usedNames.Add(name))
        {
            name += "_";
        }

        return name;
    }

    private static ShaderParameterDefinition GetShaderParameterDefinition(SymbolTypeInfo typeInfo)
    {
        if (!uniform_types.TryGetValue(typeInfo.ParameterType, out var uniformType))
        {
            uniformType = new ShaderVariableDescription(
                BaseType: "object?",
                VectorTypes: [],
                LargeMatrixType: null,
                Errors: [$"Unsupported uniform object type: {typeInfo.ParameterType} (for uniform definition '{typeInfo}')"],
                Warnings: []
            );
        }

        return uniformType.GetDefForTypeInfo(typeInfo);
    }
}
