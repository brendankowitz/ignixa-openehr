// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm.Generator.Bmm;
using Ignixa.OpenEhr.Rm.Generator.Model;

namespace Ignixa.OpenEhr.Rm.Generator.Emit;

/// <summary>
/// Emits <c>RmTypeRegistry.g.cs</c>: one factory method per registered closure, the bare-name default
/// closures, and a review comment listing every BMM property redefinition. Getters and setters are
/// lambdas over the closed CLR type, so the library needs no reflection.
/// </summary>
internal static class RegistryEmitter
{
    public const string FileName = "RmTypeRegistry.g.cs";

    /// <summary>Members of the hand-written <c>RmTypeRegistry</c> part, which would shadow same-named types.</summary>
    private static readonly string[] HandWrittenMembers =
        ["Types", "ByName", "ByClrType", "All", "TryGet", "Get", "TryGetByClrType", "CreateTypes", "DefaultClosures", "IndexByName"];

    public static KeyValuePair<string, string> Emit(RmModel model)
    {
        var methodNames = model.Closures.ToDictionary(c => c.RmName, c => "Create" + Identifier(model, c.Type), StringComparer.Ordinal);
        var duplicate = methodNames.Values.GroupBy(n => n, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Two registry closures map to the factory method name {duplicate.Key}.");
        }

        var members = methodNames.Values.Concat(HandWrittenMembers).ToHashSet(StringComparer.Ordinal);
        var renderer = new ClrTypeRenderer(model, new HashSet<string>(StringComparer.Ordinal), members);

        var writer = CodeWriter.ForGeneratedFile();
        writer.Line("public static partial class RmTypeRegistry");
        writer.Open();
        WriteRedefinitions(writer, model);
        writer.Line();

        writer.Line("private static partial RmTypeInfo[] CreateTypes() =>");
        writer.Line("[");
        foreach (var closure in model.Closures)
        {
            writer.Line($"    {methodNames[closure.RmName]}(),");
        }

        writer.Line("];");
        writer.Line();

        writer.Line("private static partial KeyValuePair<string, string>[] DefaultClosures() =>");
        writer.Line("[");
        foreach (var rmClass in model.Classes.Values.Where(c => c.IsGeneric))
        {
            writer.Line($"    new(\"{rmClass.Name}\", \"{BmmTypes.RmName(model.DefaultClosure(rmClass.Name))}\"),");
        }

        writer.Line("];");

        foreach (var closure in model.Closures)
        {
            writer.Line();
            WriteFactory(writer, model, renderer, closure, methodNames[closure.RmName]);
        }

        writer.Close();
        return new(FileName, writer.ToString());
    }

    private static void WriteRedefinitions(CodeWriter writer, RmModel model)
    {
        writer.Line("// BMM property redefinitions seen by the generator. C# classes are invariant, so the CLR property");
        writer.Line("// is declared once, with the type of the first declaration; the registry reports the redefined");
        writer.Line("// RM type, mandatory flag and cardinality for the redefining class and its descendants.");
        foreach (var redefinition in model.Redefinitions)
        {
            var rmClass = model.Classes[redefinition.ClassName];
            var attribute = rmClass.Attributes.Single(a => a.Name == redefinition.AttributeName);
            var declaring = model.Classes[attribute.DeclaringClass];
            var declared = declaring.Attributes.Single(a => a.Name == redefinition.AttributeName);
            var declaringRenderer = new ClrTypeRenderer(
                model,
                declaring.GenericParameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal));
            var mandatory = redefinition.PreviousMandatory == redefinition.RedefinedMandatory
                ? string.Empty
                : $" ({Optionality(redefinition.PreviousMandatory)} -> {Optionality(redefinition.RedefinedMandatory)})";
            writer.Line(
                $"//   {redefinition.ClassName}.{redefinition.AttributeName}: {BmmTypes.RmName(redefinition.PreviousType)} -> "
                + $"{BmmTypes.RmName(redefinition.RedefinedType)}{mandatory}; CLR property {declaring.ClrName}.{declared.ClrName} "
                + $"is {declaringRenderer.PropertyType(declared.ClrType, declared.DeclaredMandatory)}");
        }
    }

    private static void WriteFactory(CodeWriter writer, RmModel model, ClrTypeRenderer renderer, RmClosure closure, string methodName)
    {
        var clrType = renderer.TypeName(closure.Type);
        var map = closure.ArgumentMap;
        var ancestors = model.AncestorNames(closure).Select(a => $"\"{a}\"");

        writer.Line($"private static RmTypeInfo {methodName}() => new(");
        writer.Line($"    \"{closure.RmName}\",");
        writer.Line($"    typeof({clrType}),");
        writer.Line($"    isAbstract: {Literal(closure.Class.Bmm.IsAbstract)},");
        writer.Line($"    ancestors: [{string.Join(", ", ancestors)}],");
        if (closure.Class.Attributes.Count == 0)
        {
            writer.Line("    attributes: [],");
        }
        else
        {
            writer.Line("    attributes:");
            writer.Line("    [");
            foreach (var attribute in closure.Class.Attributes)
            {
                writer.Line($"        {AttributeExpression(renderer, clrType, attribute.Substitute(map))},");
            }

            writer.Line("    ],");
        }

        if (closure.Class.Bmm.Enumeration is { } enumeration)
        {
            writer.Line("    factory: null,");
            writer.Line("    enumerationItems:");
            writer.Line("    [");
            foreach (var item in enumeration.Items)
            {
                var rmValue = enumeration.IsInteger ? item.Value : StringLiteral(item.Value);
                writer.Line($"        new({StringLiteral(item.Name)}, {rmValue}, {clrType}.{RmNaming.EnumMemberName(item.Name)}),");
            }

            writer.Line("    ]);");
            return;
        }

        writer.Line(closure.Class.Bmm.IsAbstract ? "    factory: null);" : $"    factory: static () => new {clrType}());");
    }

    /// <summary>A C# string literal; BMM item names and values are plain text, but quotes and backslashes are escaped anyway.</summary>
    private static string StringLiteral(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static string AttributeExpression(ClrTypeRenderer renderer, string ownerClrType, RmAttribute attribute)
    {
        var container = attribute.RmType as BmmContainerType;
        var propertyType = renderer.PropertyType(attribute.ClrType, attribute.DeclaredMandatory);
        var elementType = attribute.ClrType is BmmContainerType clrContainer
            ? renderer.TypeName(clrContainer.Element)
            : renderer.RuntimeType(attribute.ClrType, attribute.DeclaredMandatory);
        var castValue = propertyType switch
        {
            "object?" => "v",
            _ when propertyType.EndsWith('?', StringComparison.Ordinal) => $"({propertyType})v",
            _ => $"({propertyType})v!",
        };

        // List, Set and Hash attributes get a factory for their empty CLR container so readers can fill one
        // without reflection; Array<Octet> is a byte[], built whole from its encoded form instead.
        var containerClrType = renderer.TypeName(attribute.ClrType);
        var createContainer = attribute.ClrType is BmmContainerType && containerClrType != "byte[]"
            ? $", createContainer: static () => new {containerClrType}()"
            : string.Empty;

        return $"new(\"{attribute.Name}\", \"{BmmTypes.ElementRmName(attribute.RmType)}\", "
            + $"typeof({renderer.RuntimeType(attribute.ClrType, attribute.DeclaredMandatory)}), "
            + $"elementClrType: typeof({elementType}), "
            + $"containerType: {(container is null ? "null" : $"\"{container.Container}\"")}, "
            + $"isMandatory: {Literal(attribute.IsMandatory)}, "
            + $"acceptsNull: {Literal(propertyType.EndsWith('?', StringComparison.Ordinal))}, "
            + $"cardinalityLower: {Literal(attribute.Cardinality?.Lower)}, cardinalityUpper: {Literal(attribute.Cardinality?.Upper)}, "
            + $"getter: static o => (({ownerClrType})o).{attribute.ClrName}, "
            + $"setter: static (o, v) => (({ownerClrType})o).{attribute.ClrName} = {castValue}{createContainer})";
    }

    /// <summary>A C# identifier for a closure: <c>DvIntervalOfDvQuantity</c>, <c>VersionOfAny</c>.</summary>
    private static string Identifier(RmModel model, BmmType type) => type switch
    {
        BmmNamedType { Arguments.Count: 0 } named when named.Name == BmmTypes.Any => BmmTypes.Any,
        BmmNamedType { Arguments.Count: 0 } named => model.Classes[named.Name].ClrName,
        BmmNamedType named => $"{model.Classes[named.Name].ClrName}Of{string.Join("And", named.Arguments.Select(a => Identifier(model, a)))}",
        _ => throw new InvalidDataException($"Closure argument {BmmTypes.RmName(type)} is not a class."),
    };

    private static string Optionality(bool isMandatory) => isMandatory ? "mandatory" : "optional";

    private static string Literal(bool value) => value ? "true" : "false";

    private static string Literal(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "null";
}
