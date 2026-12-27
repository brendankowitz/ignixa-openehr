// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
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
/// <remarks>
/// A written document must be one the reader accepts with the same options (design section 7, "check emitted shapes
/// against read-side limits too"), so each read-side field limit is checked here, before the part it bounds is written:
/// the whole document's size (<c>output-limit</c> at the smaller of <see cref="SdtFormatOptions.MaxOutputBytes"/> and
/// <see cref="SdtFormatOptions.MaxInputBytes"/>);
/// property visits and leaves (<c>key-limit</c>, counted before anything is written); each key's root, segments and
/// suffix, at most an identifier's width (<see cref="SdtIdentifiers.MaxLength"/>), before they are grouped or written, and
/// its equivalent full length (<c>key-length-limit</c>), segments (<c>segment-limit</c>) and indices (<c>index-limit</c>); each STRUCTURED container's
/// depth (<c>depth-limit</c>); each value's encoded size, a string's lower bound before it is written (against the value
/// limit and against what the document may still hold) and every value's exact size once it is (<c>value-limit</c>);
/// and each fragment's nesting and array lengths, scanned from its written
/// bytes (<c>depth-limit</c>, <c>array-limit</c>). Nothing written is returned on a refusal.
/// </remarks>
internal static class SdtJsonOutput
{
    private const string ComposerSelf = "composer_self";
    private const string Context = "ctx";
    private const string ContextComposerSelfKey = Context + "/" + ComposerSelf;

    public static JsonElement Write(SdtEmitter emission, string root, SdtShape shape, SdtLedger ledger)
    {
        // Generous enough for a fragment the serializer itself bounds; the output's own depth is checked against MaxDepth.
        int depth = ledger.Options.MaxDepth * 2 + SdtFormatOptions.MaxNestingCeiling + 4;
        // The whole document is bounded by what the reader would accept as input as well as by the output limit.
        int outputLimit = Math.Min(ledger.Options.MaxOutputBytes, ledger.Options.MaxInputBytes);
        var buffer = new BoundedBufferWriter(outputLimit);
        SdtIdentifiers.CheckKeyPart(root.Length);
        try
        {
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { MaxDepth = depth, SkipValidation = false }))
            {
                var sink = new Sink(writer, buffer, ledger, outputLimit);
                if (shape == SdtShape.Flat)
                {
                    Flat(sink, emission, root);
                }
                else
                {
                    Structured(sink, emission, root);
                }

                writer.Flush();
            }
        }
        catch (WebTemplateGenerationException)
        {
            // The buffer's limit, raised in the template generator's terms; nothing written is returned.
            throw SdtLedger.Exceeded(SdtIssueCodes.OutputLimit, ordinal: null);
        }

        // Parsing the written document back is opaque work over at most the output limit: polled immediately before and
        // after; the copy that follows is polled by the writer as soon as this returns.
        ledger.Poll();
        using JsonDocument document = JsonDocument.Parse(buffer.WrittenSpan.ToArray(), new JsonDocumentOptions { MaxDepth = depth });
        ledger.Poll();
        return document.RootElement.Clone();
    }

    private static void Flat(Sink sink, SdtEmitter emission, string root)
    {
        int count = emission.Fields.Count + (emission.ComposerSelf ? 1 : 0);
        sink.CheckKeys(count, count);
        sink.StartObject();
        if (emission.ComposerSelf)
        {
            sink.CheckKeyLength(ContextComposerSelfKey.Length);
            sink.Writer.WriteBoolean(ContextComposerSelfKey, true);
        }

        var key = new StringBuilder();
        foreach (SdtEmittedField field in emission.Fields)
        {
            sink.CheckKey(root.Length, field, SdtShape.Flat);
            key.Clear().Append(root);
            foreach (SdtValueStep step in field.Steps)
            {
                key.Append('/').Append(step);
            }

            if (field.Suffix is { } suffix)
            {
                key.Append('|').Append(suffix);
            }

            sink.Ledger.ChargeText(key.Length);
            sink.Writer.WritePropertyName(key.ToString());
            sink.Value(field);
        }

        sink.Writer.WriteEndObject();
    }

    private static void Structured(Sink sink, SdtEmitter emission, string root)
    {
        var tree = new Occurrence();
        foreach (SdtEmittedField field in emission.Fields)
        {
            Occurrence current = tree;
            foreach (SdtValueStep step in field.Steps)
            {
                sink.Ledger.ChargeWork(1);
                SdtIdentifiers.CheckKeyPart(step.Name.Length);
                current = current.Child(step.ToString());
            }

            current.Leaves.Add(field);
        }

        // The document's members, the ctx object's one and every occurrence object's; a sole bare item has no object.
        long properties = 1 + (emission.ComposerSelf ? 2 : 0);
        var pending = new Stack<Occurrence>([tree]);
        while (pending.TryPop(out Occurrence? occurrence))
        {
            sink.Ledger.ChargeWork(1 + occurrence.Children.Count);
            properties += occurrence.Leaves.Count + occurrence.Children.Count;
            foreach ((_, Occurrence child) in occurrence.Children)
            {
                if (!child.IsSoleBareValue)
                {
                    pending.Push(child);
                }
            }
        }

        sink.CheckKeys(properties, emission.Fields.Count + (emission.ComposerSelf ? 1 : 0));
        sink.StartObject();
        if (emission.ComposerSelf)
        {
            sink.CheckKeyLength(ContextComposerSelfKey.Length);
            sink.Writer.WritePropertyName(Context);
            sink.StartObject();
            sink.Writer.WriteBoolean(ComposerSelf, true);
            sink.Writer.WriteEndObject();
        }

        sink.Writer.WritePropertyName(root);
        Object(sink, tree, root.Length);
        sink.Writer.WriteEndObject();
    }

    private static void Object(Sink sink, Occurrence occurrence, int rootLength)
    {
        sink.StartObject();
        foreach (SdtEmittedField leaf in occurrence.Leaves)
        {
            bool carrier = leaf.Suffix is null;
            if (carrier && !(leaf.BareType is { } type && SdtValueCarriers.IsBareValue(type, SdtShape.Structured)))
            {
                // A bare value beside other parts with no |value carrier has no STRUCTURED form.
                throw SdtRefusals.Refuse(SdtIssueCodes.Unrepresentable, SdtIssueCodes.UnrepresentableMessage, ordinal: null);
            }

            sink.CheckKey(rootLength, leaf, SdtShape.Structured, carrier);
            sink.Writer.WritePropertyName("|" + (leaf.Suffix ?? SdtValueCarriers.ValueSuffix));
            sink.Value(leaf);
        }

        foreach ((string name, Occurrence child) in occurrence.Children)
        {
            sink.Writer.WritePropertyName(name);
            sink.StartArray();
            if (child.IsSoleBareValue)
            {
                sink.CheckKey(rootLength, child.Leaves[0], SdtShape.Structured);
                sink.Value(child.Leaves[0]);
            }
            else
            {
                Object(sink, child, rootLength);
            }

            sink.Writer.WriteEndArray();
        }

        sink.Writer.WriteEndObject();
    }

    /// <summary>The writer, its buffer and the read-side limits every part is checked against before it is written.</summary>
    private sealed class Sink(Utf8JsonWriter writer, BoundedBufferWriter buffer, SdtLedger ledger, int outputLimit)
    {
        private const int Quotes = 2;

        // UTF-16 units of one string segment: its escape scratch and buffer request stay a few tens of KiB.
        private const int StringSegment = 4096;

        // An unindexed STRUCTURED segment's one item is read at array position 0, spelled ":0" in the equivalent key.
        private const int ImpliedIndexLength = 2;

        public Utf8JsonWriter Writer { get; } = writer;

        public SdtLedger Ledger { get; } = ledger;

        private SdtFormatOptions Options => Ledger.Options;

        /// <summary>Refuses more property visits or leaves than a reader takes (<c>key-limit</c>).</summary>
        public void CheckKeys(long properties, long leaves)
        {
            if (properties > Options.MaxKeys || leaves > Options.MaxKeys)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.KeyLimit, ordinal: null);
            }
        }

        public void CheckKeyLength(long length)
        {
            if (length > Options.MaxKeyLength)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.KeyLengthLimit, ordinal: null);
            }
        }

        /// <summary>
        /// Checks the key of <paramref name="field"/> as reading would see it: its length (STRUCTURED: the equivalent FLAT
        /// key, an unindexed segment's array position spelled <c>:0</c> and a <c>|value</c> carrier included), its segments
        /// counting the root, and every segment and suffix index.
        /// </summary>
        public void CheckKey(int rootLength, SdtEmittedField field, SdtShape shape, bool valueCarrier = false)
        {
            Ledger.ChargeWork(1 + field.Steps.Length);
            long length = rootLength;
            foreach (SdtValueStep step in field.Steps)
            {
                SdtIdentifiers.CheckKeyPart(step.Name.Length);
                int index = step.Index is { } explicitIndex ? 1 + Digits(explicitIndex) : shape == SdtShape.Structured ? ImpliedIndexLength : 0;
                length += 1 + (step.IsRmAttribute ? 1 : 0) + step.Name.Length + index;
            }

            string? suffix = field.Suffix ?? (valueCarrier ? SdtValueCarriers.ValueSuffix : null);
            int colon = suffix?.IndexOf(':', StringComparison.Ordinal) ?? -1;
            SdtIdentifiers.CheckKeyPart(colon >= 0 ? colon : suffix?.Length ?? 0);
            length += suffix is null ? 0 : 1 + suffix.Length;
            CheckKeyLength(length);
            if (1 + field.Steps.Length > Options.MaxSegments)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.SegmentLimit, ordinal: null);
            }

            foreach (SdtValueStep step in field.Steps)
            {
                CheckIndex(step.Index);
            }

            if (colon >= 0)
            {
                CheckIndex(int.Parse(suffix.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Starts an object, refusing one deeper than a reader takes (<c>depth-limit</c>; the document object is 1).</summary>
        public void StartObject()
        {
            CheckDepth(Writer.CurrentDepth + 1);
            Writer.WriteStartObject();
        }

        public void StartArray()
        {
            CheckDepth(Writer.CurrentDepth + 1);
            Writer.WriteStartArray();
        }

        /// <summary>
        /// Writes a field's value within <see cref="SdtFormatOptions.MaxValueBytes"/> encoded (<c>value-limit</c>): a string
        /// whose UTF-16 length and quotes already exceed it is refused unwritten; a fragment with no canonical form is
        /// refused at the field's innermost uncarried member, and its nesting and arrays are scanned from its bytes against
        /// the depth and array limits.
        /// </summary>
        public void Value(SdtEmittedField field)
        {
            SdtValueToken value = field.Value;
            if (value.Kind == SdtValueTokenKind.String)
            {
                String(value.Text!);
                return;
            }

            if (value.Kind != SdtValueTokenKind.Fragment)
            {
                long start = Writer.BytesCommitted + Writer.BytesPending;
                value.WriteTo(Writer, SdtIssueCodes.RootPath);
                CheckValueBytes(Writer.BytesCommitted + Writer.BytesPending - start);
                return;
            }

            int depth = Writer.CurrentDepth;
            Writer.Flush();
            int from = buffer.WrittenSpan.Length;

            // The canonical serializer is opaque and its string bytes are only charged once written (below): it is polled
            // immediately before it starts and as soon as it returns.
            Ledger.Poll();
            value.WriteTo(Writer, field.Path?.ToString() ?? SdtIssueCodes.RootPath);
            Writer.Flush();
            Ledger.Poll();
            ReadOnlySpan<byte> fragment = buffer.WrittenSpan[from..];
            CheckValueBytes(fragment.Length);
            ScanFragment(fragment, depth);
        }

        private void CheckValueBytes(long length)
        {
            if (length > Options.MaxValueBytes)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.ValueLimit, ordinal: null);
            }
        }

        /// <summary>
        /// Writes a string value. Its least encoded size (one byte per UTF-16 unit, and the quotes) must fit both the value
        /// limit and what the document may still hold, or it is refused unwritten (<c>value-limit</c>, then
        /// <c>output-limit</c>). A long string is written in bounded segments, never split inside a surrogate pair:
        /// <see cref="Utf8JsonWriter"/> sizes its escape scratch and its buffer request for a whole token at the worst-case
        /// expansion (about 18 bytes per unit), which would allocate far beyond a small output limit before the buffer
        /// refuses the bytes.
        /// </summary>
        private void String(string text)
        {
            if ((long)text.Length + Quotes > Options.MaxValueBytes)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.ValueLimit, ordinal: null);
            }

            long start = Writer.BytesCommitted + Writer.BytesPending;
            if (start + text.Length + Quotes > outputLimit)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.OutputLimit, ordinal: null);
            }

            if (text.Length <= StringSegment)
            {
                Writer.WriteStringValue(text);
            }
            else
            {
                for (int offset = 0; offset < text.Length;)
                {
                    int length = Math.Min(StringSegment, text.Length - offset);
                    if (offset + length < text.Length && char.IsHighSurrogate(text[offset + length - 1]))
                    {
                        length--;
                    }

                    Writer.WriteStringValueSegment(text.AsSpan(offset, length), isFinalSegment: offset + length == text.Length);
                    offset += length;
                }
            }

            CheckValueBytes(Writer.BytesCommitted + Writer.BytesPending - start);
        }

        /// <summary>
        /// Walks a written fragment's tokens as the reader walks its DOM: every object and array within
        /// <see cref="SdtFormatOptions.MaxDepth"/> counted from the document (the fragment sits one below
        /// <paramref name="enclosing"/>), every array within <see cref="SdtFormatOptions.MaxArrayLength"/>.
        /// </summary>
        private void ScanFragment(ReadOnlySpan<byte> fragment, int enclosing)
        {
            Ledger.ChargeWork(SdtLedger.ScanUnits(fragment.Length));
            var reader = new Utf8JsonReader(fragment, new JsonReaderOptions { MaxDepth = Writer.Options.MaxDepth });
            var items = new Stack<int>();
            while (reader.Read())
            {
                Ledger.ChargeWork(1);
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        CountItem(items);
                        CheckDepth(enclosing + 1 + reader.CurrentDepth);
                        items.Push(reader.TokenType == JsonTokenType.StartArray ? 0 : -1);
                        break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        items.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        break;
                    default:
                        CountItem(items);
                        break;
                }
            }
        }

        /// <summary>Counts one more item of the enclosing array, if the enclosing container is one (an object is -1).</summary>
        private void CountItem(Stack<int> items)
        {
            if (items.TryPeek(out int count) && count >= 0)
            {
                if (count + 1 > Options.MaxArrayLength)
                {
                    throw SdtLedger.Exceeded(SdtIssueCodes.ArrayLimit, ordinal: null);
                }

                items.Pop();
                items.Push(count + 1);
            }
        }

        private void CheckDepth(int depth)
        {
            if (depth > Options.MaxDepth)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.DepthLimit, ordinal: null);
            }
        }

        private void CheckIndex(int? index)
        {
            if (index > Options.MaxIndex)
            {
                throw SdtLedger.Exceeded(SdtIssueCodes.IndexLimit, ordinal: null);
            }
        }

        private static int Digits(int value) => value < 10 ? 1 : (int)Math.Floor(Math.Log10(value)) + 1;
    }

    /// <summary>One occurrence object of the STRUCTURED tree: its own fields, then its segments in first-emitted order.</summary>
    private sealed class Occurrence
    {
        private readonly Dictionary<string, Occurrence> _byName = new(StringComparer.Ordinal);

        public List<SdtEmittedField> Leaves { get; } = [];

        public List<(string Name, Occurrence Child)> Children { get; } = [];

        /// <summary>Gets a value indicating whether the occurrence is written as one primitive item, not an object.</summary>
        public bool IsSoleBareValue => Children.Count == 0 && Leaves is [{ Suffix: null }];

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
