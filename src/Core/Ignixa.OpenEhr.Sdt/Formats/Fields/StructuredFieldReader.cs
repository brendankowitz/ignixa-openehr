// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Ast;
using Ignixa.OpenEhr.Sdt.Parsing;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// Reads a STRUCTURED document (Simplified Formats 4.4) into the same <see cref="SdtField"/> stream as FLAT: a guarded
/// iterative walk over the caller's DOM with an explicit stack, not another language. The document object holds one
/// composition root object and optionally <c>ctx</c>. Below an occurrence object every path segment is a property whose
/// value is a non-empty array of primitives (bare values) or occurrence objects; <c>|</c> properties hold primitives, or
/// a canonical object for <c>|raw</c>. Each property name is parsed with the FLAT segment or suffix production to its end,
/// so no name spans a <c>/</c>.
/// </summary>
/// <remarks>
/// An unindexed segment's items take their array position as index, marked as implied for the binder (a sole item of a
/// single-occurrence node has no index); an explicitly indexed property (<c>id:i</c>) holds exactly one item, and one
/// node spelled both ways in one object is refused. Empty objects and arrays, nested arrays, nulls and repeated decoded
/// member names are refused. Depth counts actual objects and arrays from the document object (1); each container is
/// checked against the depth, property, array, index and key budgets before it is entered.
/// </remarks>
internal static class StructuredFieldReader
{
    private const string ContextProperty = "ctx";

    /// <summary>Yields the fields of <paramref name="input"/> lazily, depth first; the first malformed property refuses the document.</summary>
    public static IEnumerable<SdtField> Read(JsonElement input, SdtContext context)
    {
        if (input.ValueKind != JsonValueKind.Object)
        {
            throw SdtRefusals.Shape(ordinal: null);
        }

        context.Ledger.ChargeKeys(input.GetPropertyCount());
        var frames = new Stack<StructuredFrame>();
        frames.Push(StructuredFrame.ForObject(input, StructuredFrameKind.Document, path: null, depth: 1, ordinal: -1));
        int visits = 0;
        while (frames.TryPeek(out StructuredFrame? frame))
        {
            SdtField? field;
            if (frame.IsArray)
            {
                if (!frame.TryNextItem(out JsonElement item))
                {
                    frames.Pop();
                    continue;
                }

                field = Item(frame, item, frames, context);
            }
            else
            {
                if (!frame.TryNextProperty(out JsonProperty property))
                {
                    frames.Pop();
                    continue;
                }

                field = Property(frame, property, visits++, frames, context);
            }

            if (field is not null)
            {
                yield return field;
            }
        }
    }

    private static SdtField? Property(StructuredFrame frame, JsonProperty property, int ordinal, Stack<StructuredFrame> frames, SdtContext context)
    {
        string name = SdtJsonGuards.Name(property, context, ordinal);

        // The name is parsed, and so its segment or suffixes bounded, before the frame hashes it to refuse a repeat.
        StructuredPropertyName? parsed = frame.Kind switch
        {
            StructuredFrameKind.Document when name == ContextProperty => null,
            StructuredFrameKind.Document => Parse(name, StructuredPropertyRole.Root, context, ordinal),
            StructuredFrameKind.Occurrence => Parse(name, StructuredPropertyRole.Segment, context, ordinal),
            StructuredFrameKind.Context => Parse(name, StructuredPropertyRole.ContextField, context, ordinal),
            _ when name is ['|', ..] => Parse(name, StructuredPropertyRole.Segment, context, ordinal),
            _ => throw SdtRefusals.Shape(ordinal),
        };
        frame.AddName(name, context, ordinal);
        JsonElement value = property.Value;
        int depth = frame.Depth + 1;
        switch (frame.Kind)
        {
            case StructuredFrameKind.Document when parsed is null:
                Enter(value, depth, context, ordinal);
                frames.Push(StructuredFrame.ForObject(value, StructuredFrameKind.Context, path: null, depth, ordinal));
                return null;
            case StructuredFrameKind.Document:
                FlatSegment root = parsed!.Segment!;
                Enter(value, depth, context, ordinal);
                frames.Push(StructuredFrame.ForObject(value, StructuredFrameKind.Occurrence, new StructuredPath(null, root, ordinal, IsIndexImplied: false), depth, ordinal));
                return null;
            case StructuredFrameKind.Occurrence:
                if (parsed!.Segment is not { } segment)
                {
                    return Leaf(frame.Path!, parsed.Suffixes, value, ordinal, depth, isContext: false, context);
                }

                frame.AddEncoding(segment, context, ordinal);
                CheckSegments(frame.Path!.Count + 1, context, ordinal);
                frames.Push(Items(value, StructuredFrameKind.SegmentItems, frame.Path, segment, depth, context, ordinal));
                return null;
            case StructuredFrameKind.Context:
                FlatSegment field = parsed!.Segment!;
                frame.AddEncoding(field, context, ordinal);
                return ContextValue(field, value, ordinal, depth, frames, context);
            default:
                return Leaf(frame.Path!, parsed!.Suffixes, value, ordinal, depth, isContext: true, context);
        }
    }

    private static SdtField? ContextValue(FlatSegment field, JsonElement value, int ordinal, int depth, Stack<StructuredFrame> frames, SdtContext context)
    {
        CheckSegments(2, context, ordinal);
        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                frames.Push(Items(value, StructuredFrameKind.ContextItems, path: null, field, depth, context, ordinal));
                return null;
            case JsonValueKind.Object:
                Enter(value, depth, context, ordinal);
                frames.Push(StructuredFrame.ForObject(value, StructuredFrameKind.ContextParts, new StructuredPath(null, field, ordinal, IsIndexImplied: false), depth, ordinal));
                return null;
            default:
                return Leaf(new StructuredPath(null, field, ordinal, IsIndexImplied: false), [], value, ordinal, depth, isContext: true, context);
        }
    }

    private static SdtField? Item(StructuredFrame frame, JsonElement item, Stack<StructuredFrame> frames, SdtContext context)
    {
        FlatSegment spelled = frame.Segment!;
        int ordinal = frame.Ordinal;
        context.Ledger.ChargeWork(1 + SdtLedger.ScanUnits(spelled.Name.Length), ordinal);
        bool implied = spelled.Index is null;
        FlatSegment segment = implied
            ? new FlatSegment(spelled.Name, spelled.IsRmAttribute, frame.Position, spelled.Span, new SdtSpan(spelled.Span.End, 0))
            : spelled;
        var path = new StructuredPath(frame.Path, segment, ordinal, implied);
        bool isContext = frame.Kind == StructuredFrameKind.ContextItems;
        switch (item.ValueKind)
        {
            case JsonValueKind.Object:
                int depth = frame.Depth + 1;
                Enter(item, depth, context, ordinal);
                StructuredFrameKind kind = isContext ? StructuredFrameKind.ContextParts : StructuredFrameKind.Occurrence;
                frames.Push(StructuredFrame.ForObject(item, kind, path, depth, ordinal));
                return null;
            case JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                return Leaf(path, [], item, ordinal, frame.Depth + 1, isContext, context);
            default:
                throw SdtRefusals.Shape(ordinal);
        }
    }

    /// <summary>Builds the field for a primitive (or raw fragment) at <paramref name="path"/>, assembled from the properties that led to it.</summary>
    private static SdtField Leaf(StructuredPath path, ImmutableArray<FlatSuffix> suffixes, JsonElement value, int ordinal, int depth, bool isContext, SdtContext context)
    {
        SdtJsonGuards.CheckValue(value, suffixes, context, ordinal, depth);
        int suffixLength = suffixes.IsEmpty ? 0 : suffixes.Length + suffixes.Sum(suffix => suffix.Span.Length);
        int keyLength = (isContext ? ContextProperty.Length + 1 : 0) + path.KeyLength + suffixLength;
        if (keyLength > context.Options.MaxKeyLength)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.KeyLengthLimit, ordinal);
        }

        var span = new SdtSpan(0, suffixes.IsEmpty ? path.Segment.Span.End : suffixes[^1].Span.End);
        if (isContext)
        {
            return new SdtField(new FlatContextKey(path.Segment, suffixes, span), value, ordinal)
            {
                PartOrdinals = [path.Ordinal, ordinal],
                ImpliedIndexes = [path.IsIndexImplied],
            };
        }

        context.Ledger.ChargeWork(path.Count, ordinal);
        StructuredPath root = path.Top();
        (ImmutableArray<FlatSegment> segments, ImmutableArray<int> ordinals, ImmutableArray<bool> implied) = path.Below();
        return new SdtField(new FlatCompositionKey(root.Segment, segments, suffixes, span), value, ordinal)
        {
            PartOrdinals = [root.Ordinal, .. ordinals, ordinal],
            ImpliedIndexes = implied,
        };
    }

    /// <summary>Checks a segment's array before it is entered: non-empty, within the array, index and depth limits, one item when indexed.</summary>
    private static StructuredFrame Items(JsonElement value, StructuredFrameKind kind, StructuredPath? path, FlatSegment segment, int depth, SdtContext context, int ordinal)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw SdtRefusals.Shape(ordinal);
        }

        int length = value.GetArrayLength();
        if (length > context.Options.MaxArrayLength)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.ArrayLimit, ordinal);
        }

        if (length == 0 || (segment.Index is not null && length != 1))
        {
            throw SdtRefusals.Shape(ordinal);
        }

        // Array positions are the indices of an unindexed segment: the last must be within MaxIndex as an explicit `:i` would.
        if (segment.Index is null && length - 1 > context.Options.MaxIndex)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.IndexLimit, ordinal, new SdtSpan(segment.Span.End, 0));
        }

        CheckDepth(depth, context, ordinal);
        return StructuredFrame.ForArray(value, kind, path, segment, depth, ordinal);
    }

    /// <summary>Checks an object before it is entered: non-empty, within the depth limit, its property visits charged.</summary>
    private static void Enter(JsonElement value, int depth, SdtContext context, int ordinal)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw SdtRefusals.Shape(ordinal);
        }

        CheckDepth(depth, context, ordinal);
        SdtJsonGuards.CheckObject(value, context, ordinal);
    }

    private static void CheckDepth(int depth, SdtContext context, int ordinal)
    {
        if (depth > context.Options.MaxDepth)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal);
        }
    }

    private static void CheckSegments(int count, SdtContext context, int ordinal)
    {
        if (count > context.Options.MaxSegments)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.SegmentLimit, ordinal);
        }
    }

    private static StructuredPropertyName Parse(string name, StructuredPropertyRole role, SdtContext context, int ordinal)
    {
        try
        {
            return FlatKeyParser.ParseProperty(name, role, context.Options);
        }
        catch (FlatParseAbortedException aborted)
        {
            throw SdtRefusals.AtField(aborted.Issue, ordinal);
        }
    }
}
