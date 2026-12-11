// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// The bounded check a supplied Bundle entry passes before anything else reads it: the projection, admission, claim
/// decoding and the dom-5 label lift all run only on input it accepted, so their work is bounded by its limits.
/// </summary>
internal sealed class SuppliedWireCheck
{
    /// <summary>
    /// The most JSON text, in approximate serialized bytes (names, values and punctuation), a supplied entry may hold.
    /// Every later pass over the entry is linear in it.
    /// </summary>
    internal const int MaxSuppliedJsonBytes = 16 * 1024 * 1024;

    private long _remaining = MaxSuppliedJsonBytes;

    private SuppliedWireCheck()
    {
    }

    /// <summary>
    /// Returns why a supplied resource cannot be published as a top-level Bundle entry, or null.
    /// <list type="bullet">
    /// <item>Depth: like the writer, it is charged at its emitted depth (the Bundle object, entry array and entry object
    /// enclose it), and <see cref="FhirJson"/> opens at most <see cref="FhirTargetWriter.MaxJsonContainers"/> containers.</item>
    /// <item>Size: at most <see cref="MaxSuppliedJsonBytes"/> of JSON text, so no later pass can be driven by repeated
    /// members or wide containers past that bound.</item>
    /// <item>Wire form: text must be well-formed UTF-16, property names included, and numbers finite.</item>
    /// </list>
    /// Every container counts, known to R4 or not, including a duplicate-named object (written as parsed, through a
    /// writer that stops at the limits) and a CLR value read in its wire form. Iterative, and it reads nothing past the
    /// first limit it meets. Materializing one container's members is System.Text.Json's, linear in the caller's DOM.
    /// </summary>
    public static WriteFailure? Unfit(JsonObject resource) => new SuppliedWireCheck().Check(resource);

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

    private WriteFailure? Check(JsonObject resource)
    {
        Stack<(JsonNode Node, int Level)> pending = new([(resource, FhirTargetWriter.TopLevelEnclosingContainers + 1)]);
        while (pending.TryPop(out var next))
        {
            var (node, level) = next;

            // The containers this node may still open, itself included.
            var allowed = FhirTargetWriter.MaxJsonContainers - level + 1;
            if (node is JsonValue scalar)
            {
                if (CheckScalar(scalar, allowed) is { } failure)
                {
                    return failure;
                }

                continue;
            }

            if (allowed < 1)
            {
                return WriteFailure.SuppliedTooDeep;
            }

            if (!Charge(2))
            {
                return WriteFailure.SuppliedTooLarge;
            }

            if (node is JsonArray array)
            {
                foreach (var item in array)
                {
                    if (!Charge(1))
                    {
                        return WriteFailure.SuppliedTooLarge;
                    }

                    if (item is not null)
                    {
                        pending.Push((item, level + 1));
                    }
                }

                continue;
            }

            try
            {
                foreach (var (name, value) in (JsonObject)node)
                {
                    if (!Charge(name.Length + 4))
                    {
                        return WriteFailure.SuppliedTooLarge;
                    }

                    if (value is not null)
                    {
                        pending.Push((value, level + 1));
                    }
                }
            }
            catch (ArgumentException)
            {
                // Duplicate names: the object cannot be enumerated, but it can be written as parsed, within the limits.
                if (Write(node, allowed) is { } failure)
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
    }

    private WriteFailure? CheckScalar(JsonValue scalar, int allowed)
    {
        if (scalar.TryGetValue<JsonElement>(out var element))
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    try
                    {
                        return Charge(element.GetString()!.Length + 2) ? null : WriteFailure.SuppliedTooLarge; // Refuses an escaped lone surrogate.
                    }
                    catch (InvalidOperationException)
                    {
                        return WriteFailure.SuppliedUnreadable;
                    }

                case JsonValueKind.Object or JsonValueKind.Array:
                    return allowed < 1 ? WriteFailure.SuppliedTooDeep : Write(scalar, allowed);
                case JsonValueKind.Number:
                    return Charge(element.GetRawText().Length) ? null : WriteFailure.SuppliedTooLarge; // Its text can be arbitrarily long.
                default:
                    return Charge(5) ? null : WriteFailure.SuppliedTooLarge;
            }
        }

        // A CLR lone surrogate or non-finite number would be written as U+FFFD, or not at all.
        if (scalar.TryGetValue<string>(out var text))
        {
            return !PrimitiveText.IsWellFormedUtf16(text) ? WriteFailure.SuppliedUnreadable
                : Charge(text.Length + 2) ? null : WriteFailure.SuppliedTooLarge;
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

        return kind is (JsonValueKind.Object or JsonValueKind.Array) && allowed < 1 ? WriteFailure.SuppliedTooDeep : Write(scalar, allowed);
    }

    // Writes the value as it would be published, at most maxDepth containers deep and within the remaining size, into
    // a sink that keeps nothing. The writer refuses a container past that depth; the sink stops at the size limit;
    // anything else refused (an escaped lone surrogate, a CLR value) has no faithful wire form.
    private WriteFailure? Write(JsonNode node, int maxDepth)
    {
        var sink = new BoundedSink(_remaining);
        using var writer = new Utf8JsonWriter(sink, new JsonWriterOptions { MaxDepth = Math.Max(maxDepth, 1) });
        try
        {
            node.WriteTo(writer);
            writer.Flush();
            return Charge(sink.Written) ? null : WriteFailure.SuppliedTooLarge;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return sink.Exceeded ? WriteFailure.SuppliedTooLarge
                : writer.CurrentDepth >= maxDepth ? WriteFailure.SuppliedTooDeep
                : WriteFailure.SuppliedUnreadable;
        }
    }

    private bool Charge(long bytes)
    {
        _remaining -= bytes;
        return _remaining >= 0;
    }

    // An output that discards what is written and refuses to grow past its limit. It refuses when the writer asks for more
    // room, never when it commits, so disposing the writer cannot throw. A requested span is at most six times the text
    // it encodes (escaping), so a request whose minimal size no longer fits is refused before it is allocated.
    private sealed class BoundedSink(long limit) : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[4096];

        public long Written { get; private set; }

        public bool Exceeded { get; private set; }

        public void Advance(int count) => Written += count;

        public Memory<byte> GetMemory(int sizeHint = 0) => GetBuffer(sizeHint);

        public Span<byte> GetSpan(int sizeHint = 0) => GetBuffer(sizeHint);

        private byte[] GetBuffer(int sizeHint)
        {
            if (Written + (sizeHint / 6) > limit)
            {
                Exceeded = true;
                throw new InvalidOperationException("The supplied JSON exceeds its size limit.");
            }

            if (sizeHint > _buffer.Length)
            {
                _buffer = new byte[sizeHint];
            }

            return _buffer;
        }
    }
}
