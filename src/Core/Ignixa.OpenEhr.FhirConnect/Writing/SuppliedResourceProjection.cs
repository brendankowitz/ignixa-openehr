// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Copies only R4 wire properties, before any admission, label snapshot or reference collection.</summary>
internal sealed partial class SuppliedResourceProjection(FhirWriteOrigin origin, ICollection<FhirConnectIssue> issues)
{
    /// <summary>
    /// Returns why a supplied resource cannot be published as a top-level Bundle entry, or null. Like the writer, it is
    /// charged at its emitted depth: the Bundle object, entry array and entry object enclose it, and
    /// <see cref="FhirJson"/> opens at most <see cref="FhirTargetWriter.MaxJsonContainers"/> containers. Every
    /// container counts, known to R4 or not, including a duplicate-named object and a CLR value read in its wire form.
    /// Every value must also have a faithful wire form: text that is well-formed UTF-16 and a finite number.
    /// Iterative, and it reads nothing below the first container past the limit, so the projection (which recurses)
    /// and the serializer only ever see bounded, serializable input.
    /// </summary>
    public static WriteFailure? Unfit(JsonObject resource)
    {
        Stack<(JsonNode Node, int Level)> pending = new([(resource, FhirTargetWriter.TopLevelEnclosingContainers + 1)]);
        while (pending.TryPop(out var next))
        {
            var (node, level) = next;

            // The containers this node may still open, itself included.
            var allowed = FhirTargetWriter.MaxJsonContainers - level + 1;
            if (node is JsonValue scalar)
            {
                if (ScalarUnfit(scalar, allowed) is { } failure)
                {
                    return failure;
                }

                continue;
            }

            if (allowed < 1)
            {
                return WriteFailure.SuppliedTooDeep;
            }

            if (node is JsonArray array)
            {
                foreach (var item in array)
                {
                    if (item is not null)
                    {
                        pending.Push((item, level + 1));
                    }
                }

                continue;
            }

            try
            {
                foreach (var (_, value) in (JsonObject)node)
                {
                    if (value is not null)
                    {
                        pending.Push((value, level + 1));
                    }
                }
            }
            catch (ArgumentException)
            {
                // Duplicate names: the object cannot be enumerated, but it can be written as parsed, within the limit.
                if (WriteUnfit(node, allowed) is { } failure)
                {
                    return failure;
                }
            }
            catch (InvalidOperationException)
            {
                // A property name that is not well-formed UTF-16 (an escaped lone surrogate) cannot even be read.
                return WriteFailure.SuppliedUnreadable;
            }
        }

        return null;

        static WriteFailure? ScalarUnfit(JsonValue scalar, int allowed)
        {
            if (scalar.TryGetValue<JsonElement>(out var element))
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.String:
                        try
                        {
                            _ = element.GetString(); // Refuses an escaped lone surrogate.
                            return null;
                        }
                        catch (InvalidOperationException)
                        {
                            return WriteFailure.SuppliedUnreadable;
                        }

                    case JsonValueKind.Object or JsonValueKind.Array:
                        return allowed < 1 ? WriteFailure.SuppliedTooDeep : WriteUnfit(scalar, allowed);
                    default:
                        return null;
                }
            }

            // A CLR lone surrogate or non-finite number would be written as U+FFFD, or not at all.
            if (scalar.TryGetValue<string>(out var text))
            {
                return PrimitiveText.IsWellFormedUtf16(text) ? null : WriteFailure.SuppliedUnreadable;
            }

            if ((scalar.TryGetValue<char>(out var character) && char.IsSurrogate(character)) || PrimitiveText.IsNonFiniteNumber(scalar))
            {
                return WriteFailure.SuppliedUnreadable;
            }

            JsonValueKind kind;
            try
            {
                kind = scalar.GetValueKind();
            }
            catch (JsonException)
            {
                // A CLR value nesting past the serializer's own default limit, or a cycle.
                return WriteFailure.SuppliedTooDeep;
            }
            catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException)
            {
                return WriteFailure.SuppliedUnreadable;
            }

            return kind is not (JsonValueKind.Object or JsonValueKind.Array) ? null
                : allowed < 1 ? WriteFailure.SuppliedTooDeep
                : WriteUnfit(scalar, allowed);
        }

        // Writes the value as it would be published, at most maxDepth containers deep. The writer refuses a container
        // past that depth; anything else it refuses (an escaped lone surrogate, a CLR value) has no faithful wire form.
        static WriteFailure? WriteUnfit(JsonNode node, int maxDepth)
        {
            using var writer = new Utf8JsonWriter(Stream.Null, new JsonWriterOptions { MaxDepth = maxDepth });
            try
            {
                node.WriteTo(writer);
                return null;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                return writer.CurrentDepth >= maxDepth ? WriteFailure.SuppliedTooDeep : WriteFailure.SuppliedUnreadable;
            }
        }
    }

    /// <summary>Copies a resource that <see cref="Unfit"/> accepted.</summary>
    public JsonObject CopyResource(JsonObject input) => CopyObject(input, null, "Resource", false, out _);

    /// <summary>
    /// Reads a supplied value as JSON string text in the wire form the projection admits it in (a CLR <c>char</c> or
    /// <c>Uri</c> as its serialized text), without the projection. <paramref name="text"/> is null for a value that is
    /// not a string. Returns false when the value has no faithful wire form, so it cannot be known what it names.
    /// </summary>
    public static bool TryReadWireString(JsonNode? value, out string? text)
    {
        text = null;
        if (value is not JsonValue scalar)
        {
            return true;
        }

        try
        {
            if (scalar.TryGetValue<JsonElement>(out var element))
            {
                text = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
                return true;
            }

            if (scalar.TryGetValue(out text))
            {
                return PrimitiveText.IsWellFormedUtf16(text);
            }

            if (scalar.TryGetValue<char>(out var character) && char.IsSurrogate(character))
            {
                return false; // A lone surrogate is written as U+FFFD, a different text.
            }

            if (PrimitiveText.IsNonFiniteNumber(scalar))
            {
                return true; // A number, not text, though it has no wire form either.
            }

            if (scalar.GetValueKind() == JsonValueKind.String)
            {
                text = JsonNode.Parse(scalar.ToJsonString())!.GetValue<string>();
            }

            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            text = null;
            return false;
        }
    }

    // A null definition denotes a Resource-valued slot: only there is resourceType a discriminator.
    private JsonObject CopyObject(JsonObject input, string? definition, string path, bool inMetadata, out bool emptied)
    {
        emptied = false;
        JsonElement raw = default;
        try
        {
            _ = input.Count;
        }
        catch (ArgumentException)
        {
            // JsonObject cannot enumerate duplicate names. Strip unknown names on the wire, but
            // preserve duplicate *known* names for the existing ambiguity/cleanup admission rule.
            raw = JsonSerializer.SerializeToElement(input);
        }

        var duplicate = raw.ValueKind == JsonValueKind.Object;
        var resource = definition is null;
        if (resource)
        {
            var type = duplicate
                ? (raw.TryGetProperty("resourceType", out var rt) && rt.ValueKind == JsonValueKind.String ? rt.GetString() : null)
                : LocalReferenceIntegrity.StringField(input, "resourceType");
            if (type is null || !R4Schema.IsConcreteResource(type))
            {
                return (JsonObject)input.DeepClone(); // Admission rejects an unknown/missing resource type.
            }

            definition = path = type;
        }

        if (!duplicate)
        {
            var copy = new JsonObject();
            foreach (var (key, value) in input)
            {
                if (TryCopyField(key, value, out var projected))
                {
                    copy.Add(key, projected);
                }
            }

            emptied = copy.Count == 0 && input.Count != 0;
            return copy;
        }

        var buffer = new ArrayBufferWriter<byte>();
        var repeatedNames = raw.EnumerateObject().Select(p => p.Name).CountBy(name => name, StringComparer.Ordinal)
            .Where(pair => pair.Value > 1).Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        var anyRetained = false;
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in raw.EnumerateObject())
            {
                if (TryCopyField(property.Name, JsonNode.Parse(property.Value.GetRawText()), out var projected, repeatedNames.Contains(property.Name)))
                {
                    anyRetained = true;
                    writer.WritePropertyName(property.Name);
                    JsonSerializer.Serialize(writer, projected);
                }
            }

            writer.WriteEndObject();
        }

        emptied = !anyRetained;
        return JsonNode.Parse(buffer.WrittenSpan)!.AsObject();

        bool TryCopyField(string key, JsonNode? value, out JsonNode? projected, bool repeated = false)
        {
            if (resource && key == "resourceType")
            {
                projected = value?.DeepClone();
                return true;
            }

            var metadata = key.StartsWith('_');
            var name = metadata ? key[1..] : key;
            if (R4Schema.ElementForJsonKey(definition!, name) is not { } field || (metadata && !R4Schema.IsPrimitive(field.Type)))
            {
                issues.Add(WriteFailure.Schema("a supplied property is not an R4 element at this position and was omitted")
                    .ToIssue(FhirConnectIssueSeverity.Warning, origin, path));
                projected = null;
                return false;
            }

            var childDefinition = metadata ? "Element" : field.Element.HoldsResources ? null
                : R4Schema.IsPrimitive(field.Type) ? string.Empty : R4Schema.ChildDefinitionPath(definition!, field.Element, field.Type);
            projected = CopyValue(value, childDefinition, path + "." + key, inMetadata || metadata, out var strippedAll,
                aligned: metadata && field.Element.IsCollection);
            if (field.Type == "Narrative" && CarriesLink(projected))
            {
                // Reference integrity does not parse XHTML, so a link could outlive the entry it names (parent decision D6).
                issues.Add(WriteFailure.Schema("supplied narrative containing links is not published, so it is omitted")
                    .ToIssue(FhirConnectIssueSeverity.Warning, origin, path + "." + key));
                if (!repeated)
                {
                    projected = null;
                    return false;
                }

                projected = new JsonObject(); // Without content, but still a second occurrence for admission to reject.
                return true;
            }

            // A single unknown-only companion disappears. A repeated known name must reach
            // admission twice, even if neither occurrence has content after projection.
            return repeated || !((inMetadata || metadata) && strippedAll);
        }
    }

    // Whether any text in a projected narrative, whatever its shape, assigns a URI-valued XHTML attribute (href, src,
    // xlink:href …) or a CSS url(). Conservative: matching text outside markup omits the narrative too. The value is
    // already bounded in depth, and the pattern is matched in linear time.
    private static bool CarriesLink(JsonNode? narrative)
    {
        if (narrative is null)
        {
            return false;
        }

        Stack<JsonElement> pending = new([JsonSerializer.SerializeToElement(narrative)]);
        while (pending.TryPop(out var element))
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String when LinkPattern().IsMatch(element.GetString()!):
                    return true;
                case JsonValueKind.Object:
                    foreach (var member in element.EnumerateObject())
                    {
                        pending.Push(member.Value);
                    }

                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        pending.Push(item);
                    }

                    break;
            }
        }

        return false;
    }

    [GeneratedRegex(@"\b(?:href|src|srcset|cite|longdesc|usemap|action|formaction|background|data|poster|codebase|classid|archive|profile|manifest)\s*=|\burl\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LinkPattern();

    private JsonNode? CopyValue(JsonNode? value, string? definition, string path, bool inMetadata, out bool emptied, bool aligned = false)
    {
        emptied = false;
        if (value is JsonValue scalar)
        {
            // A CLR-backed value (a Uri, a date, a number, an object) is read in its wire form, exactly as it will be
            // published, so admission, reference collection and label checks treat it like the same parsed JSON.
            // Parsed values and CLR strings already read as such. Unfit has bounded what serializing it can open.
            value = scalar.TryGetValue<JsonElement>(out _) || scalar.TryGetValue<string>(out _)
                ? scalar.DeepClone()
                : JsonNode.Parse(scalar.ToJsonString());
        }

        if (value is JsonObject obj)
        {
            return CopyObject(obj, definition, path, inMetadata, out emptied);
        }

        if (value is not JsonArray array)
        {
            return value;
        }

        var result = new JsonArray();
        var removed = false;
        foreach (var item in array)
        {
            var copy = CopyValue(item, item is JsonArray ? string.Empty : definition, path, inMetadata, out var strippedAll);
            if (inMetadata && strippedAll)
            {
                removed = true;
                if (aligned)
                {
                    result.Add((JsonNode?)null); // Preserve its index in the corresponding primitive array.
                }
            }
            else
            {
                result.Add(copy);
            }
        }

        emptied = removed && result.All(item => item is null);
        return result;
    }
}
