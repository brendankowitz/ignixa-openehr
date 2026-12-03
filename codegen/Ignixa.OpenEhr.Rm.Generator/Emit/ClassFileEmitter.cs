// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Rm.Generator.Bmm;
using Ignixa.OpenEhr.Rm.Generator.Model;

namespace Ignixa.OpenEhr.Rm.Generator.Emit;

/// <summary>
/// Emits one <c>public partial class</c> per RM/BASE class (a <c>public enum</c> per BMM enumeration)
/// into <c>&lt;package folder&gt;/&lt;ClrName&gt;.g.cs</c>. RM classes are grouped by their top-level RM
/// package (<c>org.openehr.rm.data_types.quantity</c> goes to <c>DataTypes/</c>); classes from
/// included schemas go to <c>Base/</c>.
/// </summary>
internal static class ClassFileEmitter
{
    private const string RmPackagePrefix = "org.openehr.rm.";

    public static KeyValuePair<string, string> Emit(RmModel model, RmClass rmClass)
    {
        var path = $"{Folder(model, rmClass)}/{rmClass.ClrName}.g.cs";
        return rmClass.Bmm.Enumeration is { } enumeration
            ? new(path, EmitEnumeration(rmClass, enumeration))
            : new(path, EmitClass(model, rmClass));
    }

    /// <summary>
    /// Integer enumerations keep their BMM values as the enum values; string enumerations get members in
    /// BMM order, and each member's summary records its RM string value.
    /// </summary>
    private static string EmitEnumeration(RmClass rmClass, BmmEnumeration enumeration)
    {
        var writer = CodeWriter.ForGeneratedFile();
        writer.Line($"/// <remarks>Generated from BMM enumeration <c>{rmClass.Name}</c> ({rmClass.Bmm.SchemaId}).</remarks>");
        writer.Line($"public enum {rmClass.ClrName}");
        writer.Open();
        for (var i = 0; i < enumeration.Items.Count; i++)
        {
            var item = enumeration.Items[i];
            if (i > 0)
            {
                writer.Line();
            }

            var rmValue = enumeration.IsInteger ? item.Value : $"\"{item.Value}\"";
            writer.Line($"/// <summary>RM item <c>{CodeWriter.EscapeXml(item.Name)}</c> = <c>{CodeWriter.EscapeXml(rmValue)}</c>.</summary>");
            writer.Line(enumeration.IsInteger ? $"{RmNaming.EnumMemberName(item.Name)} = {item.Value}," : $"{RmNaming.EnumMemberName(item.Name)},");
        }

        writer.Close();
        return writer.ToString();
    }

    private static string EmitClass(RmModel model, RmClass rmClass)
    {
        var parameters = rmClass.GenericParameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var members = rmClass.Attributes.Select(a => a.ClrName).ToHashSet(StringComparer.Ordinal);
        var renderer = new ClrTypeRenderer(model, parameters, members);

        var writer = CodeWriter.ForGeneratedFile();
        writer.Line($"/// <remarks>Generated from BMM class <c>{rmClass.Name}</c> ({rmClass.Bmm.SchemaId}).</remarks>");
        writer.Line(Declaration(rmClass, renderer));
        foreach (var parameter in rmClass.GenericParameters.Where(p => p.Constraint is not null))
        {
            writer.Line($"    where {parameter.Name} : {renderer.TypeName(model.DefaultClosure(parameter.Constraint!))}");
        }

        writer.Open();
        var first = true;
        foreach (var attribute in rmClass.DeclaredAttributes)
        {
            if (!first)
            {
                writer.Line();
            }

            first = false;
            writer.Line($"/// <summary>{AttributeFacts(attribute)}</summary>");
            writer.Line($"public {renderer.PropertyType(attribute.ClrType, attribute.DeclaredMandatory)} {attribute.ClrName} {{ get; set; }}");
        }

        writer.Close();
        return writer.ToString();
    }

    /// <summary>
    /// Facts only, never BMM documentation prose: the RM name, declared RM type, optionality and, for
    /// containers, the cardinality, e.g. <c>RM attribute links: List&lt;LINK&gt;, optional, 0..*.</c>
    /// </summary>
    private static string AttributeFacts(RmAttribute attribute)
    {
        var optionality = attribute.IsMandatory ? "mandatory" : "optional";
        var cardinality = attribute.Cardinality is { } bounds
            ? $", {bounds.Lower.ToString(CultureInfo.InvariantCulture)}..{bounds.Upper?.ToString(CultureInfo.InvariantCulture) ?? "*"}"
            : string.Empty;
        return $"RM attribute <c>{attribute.Name}</c>: <c>{CodeWriter.EscapeXml(BmmTypes.RmName(attribute.RmType))}</c>, {optionality}{cardinality}.";
    }

    private static string Declaration(RmClass rmClass, ClrTypeRenderer renderer)
    {
        var modifiers = rmClass.Bmm.IsAbstract ? "public abstract partial class" : "public partial class";
        var name = rmClass.IsGeneric ? $"{rmClass.ClrName}<{string.Join(", ", rmClass.GenericParameters.Select(p => p.Name))}>" : rmClass.ClrName;
        return rmClass.ClrBase is null ? $"{modifiers} {name}" : $"{modifiers} {name} : {renderer.TypeName(rmClass.ClrBase)}";
    }

    private static string Folder(RmModel model, RmClass rmClass)
    {
        if (rmClass.Bmm.SchemaId != model.Schema.RootSchemaId)
        {
            return "Base";
        }

        var package = rmClass.Bmm.Package!;
        if (!package.StartsWith(RmPackagePrefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"RM class {rmClass.Name} is in package {package}, outside {RmPackagePrefix}.");
        }

        return RmNaming.ClassName(package[RmPackagePrefix.Length..].Split('.')[0]);
    }
}
