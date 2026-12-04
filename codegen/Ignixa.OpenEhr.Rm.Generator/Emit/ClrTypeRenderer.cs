// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;
using Ignixa.OpenEhr.Rm.Generator.Model;

namespace Ignixa.OpenEhr.Rm.Generator.Emit;

/// <summary>
/// Renders BMM types as C# type syntax within one scope (a generated class or the registry).
/// </summary>
/// <remarks>
/// Containers: <c>List</c>, <c>Set</c> and <c>Array</c> become <c>List&lt;T&gt;</c> (except
/// <c>Array&lt;Octet&gt;</c>, which is <c>byte[]</c>) and <c>Hash&lt;K,V&gt;</c> becomes
/// <c>Dictionary&lt;K, V&gt;</c>. A class name that is also the name of a member visible in the scope
/// is written fully qualified, because inside the scope the simple name would bind to the member.
/// </remarks>
internal sealed class ClrTypeRenderer(RmModel model, IReadOnlySet<string> genericParameters, IReadOnlySet<string> memberNames)
{
    private const string Octet = "Octet";

    private static readonly Dictionary<string, string> Primitives = new(StringComparer.Ordinal)
    {
        ["String"] = "string",
        ["Integer"] = "int",
        ["Integer64"] = "long",
        ["Real"] = "double",
        ["Double"] = "double",
        ["Boolean"] = "bool",
        ["Character"] = "char",
        [Octet] = "byte",
        ["Uri"] = "string",
        [BmmTypes.Any] = "object",
    };

    private static readonly HashSet<string> ValueTypes = new(StringComparer.Ordinal) { "int", "long", "double", "bool", "char", "byte" };

    public string TypeName(BmmType type) => type switch
    {
        BmmContainerType { Container: "Array", Element: BmmNamedType { Name: Octet, Arguments.Count: 0 } } => "byte[]",
        BmmContainerType { Key: { } key } container => $"Dictionary<{TypeName(key)}, {TypeName(container.Element)}>",
        BmmContainerType container => $"List<{TypeName(container.Element)}>",
        BmmNamedType { Arguments.Count: 0 } named when genericParameters.Contains(named.Name) => named.Name,
        BmmNamedType named when model.Classes.TryGetValue(named.Name, out var rmClass) => ClassName(rmClass, named.Arguments),
        BmmNamedType { Arguments.Count: 0 } named => PrimitiveName(named.Name),
        _ => throw new InvalidDataException($"Cannot map {BmmTypes.RmName(type)} to a CLR type."),
    };

    /// <summary>Property type: nullable, except value types the BMM declares mandatory.</summary>
    public string PropertyType(BmmType type, bool isMandatory) =>
        IsValueType(type) && isMandatory ? TypeName(type) : TypeName(type) + "?";

    /// <summary>The CLR type as written in <c>typeof</c> (nullable annotations exist only for value types).</summary>
    public string RuntimeType(BmmType type, bool isMandatory) =>
        IsValueType(type) && !isMandatory ? TypeName(type) + "?" : TypeName(type);

    public bool IsValueType(BmmType type) =>
        type is BmmNamedType { Arguments.Count: 0 } named
        && !genericParameters.Contains(named.Name)
        && (model.Classes.TryGetValue(named.Name, out var rmClass)
            ? rmClass.IsEnumeration
            : ValueTypes.Contains(PrimitiveName(named.Name)));

    private string ClassName(RmClass rmClass, IReadOnlyList<BmmType> arguments)
    {
        var name = memberNames.Contains(rmClass.ClrName) ? "global::Ignixa.OpenEhr.Rm." + rmClass.ClrName : rmClass.ClrName;
        return arguments.Count == 0 ? name : $"{name}<{string.Join(", ", arguments.Select(TypeName))}>";
    }

    private static string PrimitiveName(string name)
    {
        if (Primitives.TryGetValue(name, out var clrName))
        {
            return clrName;
        }

        // ISO 8601 types keep their lexical form; openEHR-aware parsing is layered on top.
        return name.StartsWith("Iso8601_", StringComparison.Ordinal)
            ? "string"
            : throw new InvalidDataException($"BMM primitive type '{name}' has no CLR mapping.");
    }
}
