// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Writes the web template model with a <see cref="Utf8JsonWriter"/>: no reflection, so it is safe to trim and to compile ahead of time.</summary>
internal static class WebTemplateJsonWriter
{
    // Longest shortest-round-trip double is 24 characters (-1.7976931348623157E+308), plus ".0".
    private const int DoubleBufferLength = 32;

    public static void WriteTemplate(Utf8JsonWriter writer, WebTemplate template)
    {
        writer.WriteStartObject();
        writer.WriteString("templateId", template.TemplateId);
        writer.WriteString("version", template.Version);
        writer.WriteString("defaultLanguage", template.DefaultLanguage);
        WriteStrings(writer, "languages", template.Languages);
        writer.WritePropertyName("tree");
        WriteNode(writer, template.Tree);
        writer.WriteEndObject();
    }

    private static void WriteNode(Utf8JsonWriter writer, WebTemplateNode node)
    {
        writer.WriteStartObject();
        writer.WriteString("id", node.Id);
        WriteOptionalString(writer, "name", node.Name);
        WriteOptionalString(writer, "localizedName", node.LocalizedName);
        writer.WriteString("rmType", node.RmType);
        if (node.NodeId is not null)
        {
            writer.WriteString("nodeId", node.NodeId);
        }

        writer.WriteNumber("min", node.Min);
        writer.WriteNumber("max", node.Max);
        WriteStrings(writer, "dependsOn", node.DependsOn);
        WriteMap(writer, "localizedNames", node.LocalizedNames);
        WriteMap(writer, "localizedDescriptions", node.LocalizedDescriptions);
        WriteMap(writer, "annotations", node.Annotations);
        writer.WriteString("aqlPath", node.AqlPath);
        WriteArray(writer, "children", node.Children, WriteNode);
        WriteArray(writer, "inputs", node.Inputs, WriteInput);
        if (node.InContext)
        {
            writer.WriteBoolean("inContext", true);
        }

        WriteTermBindings(writer, node.TermBindings);
        WriteStrings(writer, "proportionTypes", node.ProportionTypes);
        WriteArray(writer, "cardinalities", node.Cardinalities, WriteCardinality);
        writer.WriteEndObject();
    }

    private static void WriteInput(Utf8JsonWriter writer, WebTemplateInput input)
    {
        writer.WriteStartObject();
        WriteOptionalString(writer, "suffix", input.Suffix);
        writer.WriteString("type", TypeName(input.Type));
        WriteArray(writer, "list", input.List, WriteInputValue);
        if (input.ListOpen)
        {
            writer.WriteBoolean("listOpen", true);
        }

        WriteValidation(writer, input.Validation);
        WriteOptionalString(writer, "terminology", input.Terminology);
        if (input.DefaultValue is { } defaultValue)
        {
            writer.WritePropertyName("defaultValue");
            WriteScalar(writer, defaultValue);
        }

        writer.WriteEndObject();
    }

    private static void WriteInputValue(Utf8JsonWriter writer, WebTemplateInputValue item)
    {
        writer.WriteStartObject();
        writer.WriteString("value", item.Value);
        WriteOptionalString(writer, "label", item.Label);
        if (item.Ordinal is { } ordinal)
        {
            writer.WriteNumber("ordinal", ordinal);
        }

        WriteMap(writer, "localizedLabels", item.LocalizedLabels);
        WriteMap(writer, "localizedDescriptions", item.LocalizedDescriptions);
        WriteOptionalString(writer, "currentStates", item.CurrentStates);
        WriteValidation(writer, item.Validation);
        writer.WriteEndObject();
    }

    private static void WriteValidation(Utf8JsonWriter writer, WebTemplateValidation? validation)
    {
        if (validation is null)
        {
            return;
        }

        writer.WriteStartObject("validation");
        WriteInterval(writer, "range", validation.Range);
        WriteInterval(writer, "precision", validation.Precision);
        WriteOptionalString(writer, "pattern", validation.Pattern);
        writer.WriteEndObject();
    }

    private static void WriteInterval(Utf8JsonWriter writer, string name, WebTemplateInterval? interval)
    {
        if (interval is null)
        {
            return;
        }

        writer.WriteStartObject(name);
        if (interval.Min is { } min)
        {
            writer.WriteString("minOp", interval.MinInclusive ? ">=" : ">");
            writer.WritePropertyName("min");
            WriteScalar(writer, min);
        }

        if (interval.Max is { } max)
        {
            writer.WriteString("maxOp", interval.MaxInclusive ? "<=" : "<");
            writer.WritePropertyName("max");
            WriteScalar(writer, max);
        }

        writer.WriteEndObject();
    }

    private static void WriteTermBindings(Utf8JsonWriter writer, IReadOnlyDictionary<string, WebTemplateTermBinding> bindings)
    {
        if (bindings.Count == 0)
        {
            return;
        }

        writer.WriteStartObject("termBindings");
        foreach (var (terminology, binding) in bindings)
        {
            writer.WriteStartObject(terminology);
            writer.WriteString("value", binding.Value);
            writer.WriteString("terminologyId", binding.TerminologyId);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteCardinality(Utf8JsonWriter writer, WebTemplateCardinality cardinality)
    {
        writer.WriteStartObject();
        writer.WriteNumber("min", cardinality.Min);
        writer.WriteNumber("max", cardinality.Max);
        writer.WriteStartArray("ids");
        foreach (var id in cardinality.Ids)
        {
            writer.WriteStringValue(id);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteScalar(Utf8JsonWriter writer, WebTemplateScalar scalar)
    {
        switch (scalar.Kind)
        {
            case WebTemplateScalarKind.WholeNumber:
                writer.WriteNumberValue(scalar.IntegerValue);
                break;
            case WebTemplateScalarKind.RealNumber:
                WriteReal(writer, scalar.DecimalValue);
                break;
            case WebTemplateScalarKind.Text:
                writer.WriteStringValue(scalar.TextValue);
                break;
            default:
                writer.WriteBooleanValue(scalar.BooleanValue);
                break;
        }
    }

    // Shortest form that round-trips, but never an integer literal: 1000 is written 1000.0.
    private static void WriteReal(Utf8JsonWriter writer, double value)
    {
        Span<byte> text = stackalloc byte[DoubleBufferLength];
        if (!value.TryFormat(text, out var length, default, CultureInfo.InvariantCulture))
        {
            throw new InvalidOperationException("A decimal value did not fit the formatting buffer.");
        }
        if (!text[..length].ContainsAny((byte)'.', (byte)'E'))
        {
            text[length++] = (byte)'.';
            text[length++] = (byte)'0';
        }

        writer.WriteRawValue(text[..length], skipInputValidation: true);
    }

    private static string TypeName(WebTemplateInputType type) => type switch
    {
        WebTemplateInputType.Text => "TEXT",
        WebTemplateInputType.CodedText => "CODED_TEXT",
        WebTemplateInputType.RealNumber => "DECIMAL",
        WebTemplateInputType.WholeNumber => "INTEGER",
        WebTemplateInputType.Boolean => "BOOLEAN",
        WebTemplateInputType.Date => "DATE",
        WebTemplateInputType.Time => "TIME",
        WebTemplateInputType.DateTime => "DATETIME",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static void WriteOptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        writer.WriteStartArray(name);
        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WriteMap(Utf8JsonWriter writer, string name, IReadOnlyDictionary<string, string> map)
    {
        if (map.Count == 0)
        {
            return;
        }

        writer.WriteStartObject(name);
        foreach (var (key, value) in map)
        {
            writer.WriteString(key, value);
        }

        writer.WriteEndObject();
    }

    private static void WriteArray<T>(Utf8JsonWriter writer, string name, IReadOnlyList<T> items, Action<Utf8JsonWriter, T> writeItem)
    {
        if (items.Count == 0)
        {
            return;
        }

        writer.WriteStartArray(name);
        foreach (var item in items)
        {
            writeItem(writer, item);
        }

        writer.WriteEndArray();
    }
}
