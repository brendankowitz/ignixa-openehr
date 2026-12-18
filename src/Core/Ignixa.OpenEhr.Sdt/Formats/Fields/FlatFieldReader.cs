// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// Reads a FLAT document (Simplified Formats 4.3): one object whose properties are full field keys, each with one
/// primitive, or a canonical object for a <c>|raw</c> key. Every property is yielded in document order, duplicates
/// included: nothing is looked up by name, so a repeated key is never silently replaced (the staging refuses the second
/// assignment of a slot). All property visits are charged before the first is read.
/// </summary>
internal static class FlatFieldReader
{
    /// <summary>The JSON depth of a FLAT field's value: inside the document object.</summary>
    private const int ValueDepth = 2;

    /// <summary>Yields the fields of <paramref name="input"/> lazily; the first malformed property refuses the document.</summary>
    public static IEnumerable<SdtField> Read(JsonElement input, SdtContext context)
    {
        if (input.ValueKind != JsonValueKind.Object)
        {
            throw SdtRefusals.Shape(ordinal: null);
        }

        context.Ledger.ChargeKeys(input.GetPropertyCount());
        int ordinal = 0;
        foreach (JsonProperty property in input.EnumerateObject())
        {
            yield return Read(property, context, ordinal++);
        }
    }

    private static SdtField Read(JsonProperty property, SdtContext context, int ordinal)
    {
        string name = SdtJsonGuards.Name(property, context, ordinal);
        FlatKeyParseResult parsed = FlatKeyParser.Parse(name, context.Options);
        if (!parsed.IsSuccess)
        {
            throw SdtRefusals.AtField(parsed.Issue, ordinal);
        }

        ImmutableArray<FlatSuffix> suffixes = parsed.Expression switch
        {
            FlatCompositionKey composition => composition.Suffixes,
            FlatContextKey contextKey => contextKey.Suffixes,
            _ => throw new UnreachableException("The FLAT key hierarchy is closed."),
        };
        SdtJsonGuards.CheckValue(property.Value, suffixes, context, ordinal, ValueDepth);
        return new SdtField(parsed.Expression, property.Value, ordinal);
    }
}
