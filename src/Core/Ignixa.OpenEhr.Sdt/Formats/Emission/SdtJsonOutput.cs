// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Fields;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Formats.Emission;

/// <summary>
/// Writes planned fields as one JSON document (design section 2 shape table) with a <see cref="Utf8JsonWriter"/> into a
/// <see cref="BoundedBufferWriter"/>: FLAT as one property per field; STRUCTURED grouped by occurrence, every segment an
/// array (a repeated one spelled <c>id:i</c> with one item), suffixes as <c>|x</c> properties of the occurrence object, a
/// sole bare value as a primitive item and a bare value beside other parts as its <c>|value</c> carrier where the
/// value's type has one. The returned element is parsed from the finished bytes and cloned, so the caller owns it.
/// </summary>
internal static class SdtJsonOutput
{
    private const string ComposerSelf = "composer_self";
    private const string Context = "ctx";

    public static JsonElement Write(SdtEmitter emission, string root, SdtShape shape, SdtLedger ledger)
    {
        int depth = ledger.Options.MaxDepth * 2 + SdtFormatOptions.MaxNestingCeiling + 4;
        var buffer = new BoundedBufferWriter(ledger.Options.MaxOutputBytes);
        try
        {
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { MaxDepth = depth, SkipValidation = false }))
            {
                if (shape == SdtShape.Flat)
                {
                    Flat(writer, emission, root, ledger);
                }
                else
                {
                    Structured(writer, emission, root, ledger);
                }

                writer.Flush();
            }
        }
        catch (WebTemplateGenerationException)
        {
            // The buffer's limit, raised in the template generator's terms; nothing written is returned.
            throw SdtLedger.Exceeded(SdtIssueCodes.OutputLimit, ordinal: null);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenSpan.ToArray(), new JsonDocumentOptions { MaxDepth = depth });
        return document.RootElement.Clone();
    }

    private static void Flat(Utf8JsonWriter writer, SdtEmitter emission, string root, SdtLedger ledger)
    {
        writer.WriteStartObject();
        if (emission.ComposerSelf)
        {
            writer.WriteBoolean(Context + "/" + ComposerSelf, true);
        }

        var key = new StringBuilder();
        foreach (SdtEmittedField field in emission.Fields)
        {
            key.Clear().Append(root);
            foreach (SdtValueStep step in field.Steps)
            {
                key.Append('/').Append(step);
            }

            if (field.Suffix is { } suffix)
            {
                key.Append('|').Append(suffix);
            }

            ledger.ChargeText(key.Length);
            writer.WritePropertyName(key.ToString());
            field.Value.WriteTo(writer, SdtIssueCodes.RootPath);
        }

        writer.WriteEndObject();
    }

    private static void Structured(Utf8JsonWriter writer, SdtEmitter emission, string root, SdtLedger ledger)
    {
        var tree = new Occurrence();
        foreach (SdtEmittedField field in emission.Fields)
        {
            Occurrence current = tree;
            foreach (SdtValueStep step in field.Steps)
            {
                ledger.ChargeWork(1);
                current = current.Child(step.ToString());
            }

            current.Leaves.Add(field);
        }

        writer.WriteStartObject();
        if (emission.ComposerSelf)
        {
            writer.WriteStartObject(Context);
            writer.WriteBoolean(ComposerSelf, true);
            writer.WriteEndObject();
        }

        writer.WritePropertyName(root);
        Object(writer, tree);
        writer.WriteEndObject();
    }

    private static void Object(Utf8JsonWriter writer, Occurrence occurrence)
    {
        writer.WriteStartObject();
        foreach (SdtEmittedField leaf in occurrence.Leaves)
        {
            if (leaf.Suffix is { } suffix)
            {
                writer.WritePropertyName("|" + suffix);
            }
            else if (leaf.BareType is { } type && SdtValueCarriers.IsBareValue(type, SdtShape.Structured))
            {
                writer.WritePropertyName("|" + SdtValueCarriers.ValueSuffix);
            }
            else
            {
                // A bare value beside other parts with no |value carrier has no STRUCTURED form.
                throw SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal: null);
            }

            leaf.Value.WriteTo(writer, SdtIssueCodes.RootPath);
        }

        foreach ((string name, Occurrence child) in occurrence.Children)
        {
            writer.WriteStartArray(name);
            if (child.Children.Count == 0 && child.Leaves is [{ Suffix: null } bare])
            {
                bare.Value.WriteTo(writer, SdtIssueCodes.RootPath);
            }
            else
            {
                Object(writer, child);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    /// <summary>One occurrence object of the STRUCTURED tree: its own fields, then its segments in first-emitted order.</summary>
    private sealed class Occurrence
    {
        private readonly Dictionary<string, Occurrence> _byName = new(StringComparer.Ordinal);

        public List<SdtEmittedField> Leaves { get; } = [];

        public List<(string Name, Occurrence Child)> Children { get; } = [];

        public Occurrence Child(string name)
        {
            if (!_byName.TryGetValue(name, out Occurrence? child))
            {
                child = new Occurrence();
                _byName.Add(name, child);
                Children.Add((name, child));
            }

            return child;
        }
    }
}
