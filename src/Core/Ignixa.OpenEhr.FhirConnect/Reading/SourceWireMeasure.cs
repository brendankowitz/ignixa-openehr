// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Measures the supplied JSON before anything reads it, against the per-call caps of <see cref="SourceLimits"/>: the
/// UTF-8 bytes System.Text.Json's default writer would emit for it (non-ASCII and HTML-sensitive characters escaped, no
/// indentation, the units the Bundle writer measures a supplied entry in), its nesting in containers, and the JSON values
/// it holds (the root, every member value and every array item). Every value is counted before it is visited, and a
/// name or string is counted as it is scanned, so the measure stops at the first cap it meets. The byte count is exact,
/// so a source of exactly <see cref="SourceLimits.MaxSourceBytes"/> fits and one more byte does not. Public
/// System.Text.Json APIs only.
/// <list type="bullet">
/// <item><see cref="Measure(ReadOnlySpan{byte})"/>: raw UTF-8, read once with a <see cref="Utf8JsonReader"/> before any
/// DOM exists, so input past a cap is refused without allocating for it.</item>
/// <item><see cref="Measure(JsonNode)"/>: a node tree as given. A container the caller parsed lazily is expanded when it
/// is walked (System.Text.Json has no public way to see its members otherwise), so bounding the parse of untrusted text
/// is the caller's responsibility, as on the Bundle writer's side; the raw ingress exists for that. An object whose
/// members cannot be enumerated (duplicate names in parsed text) is measured by writing it to a bounded buffer and
/// reading that back.</item>
/// </list>
/// </summary>
internal static class SourceWireMeasure
{
    /// <summary>What the measure found.</summary>
    public enum Outcome
    {
        /// <summary>Within every cap, and writable as JSON.</summary>
        Fits,

        /// <summary>More than <see cref="SourceLimits.MaxSourceBytes"/> bytes as written.</summary>
        TooLarge,

        /// <summary>The raw UTF-8 input exceeds <see cref="SourceLimits.MaxRawBytes"/> before tokenization.</summary>
        RawTooLarge,

        /// <summary>Nested deeper than <see cref="SourceLimits.MaxDepth"/> containers.</summary>
        TooDeep,

        /// <summary>More than <see cref="SourceLimits.MaxNodes"/> JSON values.</summary>
        TooManyValues,

        /// <summary>Not JSON, a value without a JSON form (a non-finite or unsupported CLR value), or a size that cannot be established.</summary>
        Unreadable,
    }

    /// <summary>Measures raw UTF-8 JSON (one value, nothing after it but whitespace) in one forward pass.</summary>
    public static Outcome Measure(ReadOnlySpan<byte> utf8) => Count(utf8).Outcome;

    /// <summary>Measures a node tree as given (see the type's remarks on lazily parsed containers).</summary>
    public static Outcome Measure(JsonNode node) => Count(node).Outcome;

    /// <summary>Returns the outcome and, when it fits, the exact number of bytes the default writer would emit.</summary>
    internal static (Outcome Outcome, long Bytes) Count(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > SourceLimits.MaxRawBytes)
        {
            return (Outcome.RawTooLarge, 0);
        }

        var tally = new Tally();
        return (tally.Utf8(utf8, depth: 1), tally.Bytes);
    }

    /// <inheritdoc cref="Count(ReadOnlySpan{byte})"/>
    internal static (Outcome Outcome, long Bytes) Count(JsonNode node)
    {
        var tally = new Tally();
        return (tally.Node(node, depth: 1), tally.Bytes);
    }

    // The bytes the default writer emits for one character outside the ASCII it writes as is: a short escape for a few
    // controls and the backslash, \uXXXX otherwise.
    private static int EscapedLength(Rune rune)
    {
        if (!JavaScriptEncoder.Default.WillEncode(rune.Value))
        {
            return rune.Utf8SequenceLength;
        }

        return rune.Value switch
        {
            '\b' or '\t' or '\n' or '\f' or '\r' or '\\' => 2,
            _ => rune.IsBmp ? 6 : 12,
        };
    }

    private sealed class Tally
    {
        private int _values;

        public long Bytes { get; private set; }

        // Raw UTF-8: one Utf8JsonReader pass. Each value token is counted before it is visited; containers open at
        // depth, the root at the depth given (a subtree read back from a bounded buffer starts deeper).
        public Outcome Utf8(ReadOnlySpan<byte> utf8, int depth)
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = SourceLimits.MaxDepth + 1 });
            Span<bool> first = stackalloc bool[SourceLimits.MaxDepth + 2];
            Span<bool> inArray = stackalloc bool[SourceLimits.MaxDepth + 2];
            var level = 0;
            try
            {
                while (reader.Read())
                {
                    var outcome = Outcome.Fits;
                    var token = reader.TokenType;
                    if (token == JsonTokenType.PropertyName)
                    {
                        outcome = Add(first[level] ? 3 : 4); // The quotes, the colon and a separator after the first.
                        first[level] = false;
                        outcome = outcome == Outcome.Fits ? RawText(reader.ValueSpan) : outcome;
                    }
                    else if (token is JsonTokenType.EndObject or JsonTokenType.EndArray)
                    {
                        level--;
                        outcome = Add(1);
                    }
                    else
                    {
                        // A value: an array item takes a separator after the first; a member value follows its name.
                        var separator = level > 0 && inArray[level] && !first[level] ? 1 : 0;
                        if (level > 0 && inArray[level])
                        {
                            first[level] = false;
                        }

                        outcome = Value() != Outcome.Fits ? Outcome.TooManyValues : Add(separator);
                        if (outcome == Outcome.Fits)
                        {
                            switch (token)
                            {
                                case JsonTokenType.StartObject or JsonTokenType.StartArray:
                                    if (depth + level > SourceLimits.MaxDepth)
                                    {
                                        return Outcome.TooDeep;
                                    }

                                    level++;
                                    first[level] = true;
                                    inArray[level] = token == JsonTokenType.StartArray;
                                    outcome = Add(1);
                                    break;
                                case JsonTokenType.String:
                                    outcome = Add(2) == Outcome.Fits ? RawText(reader.ValueSpan) : Outcome.TooLarge;
                                    break;
                                case JsonTokenType.Null:
                                    outcome = Add(4);
                                    break;
                                default:
                                    outcome = Add(reader.ValueSpan.Length); // A number or a literal, written as read.
                                    break;
                            }
                        }
                    }

                    if (outcome != Outcome.Fits)
                    {
                        return outcome;
                    }
                }

                return Outcome.Fits;
            }
            catch (JsonException)
            {
                return Outcome.Unreadable; // Not JSON, or more than one value.
            }
        }

        public Outcome Node(JsonNode? node, int depth)
        {
            if (Value() != Outcome.Fits)
            {
                return Outcome.TooManyValues;
            }

            switch (node)
            {
                case null:
                    return Add(4); // null
                case JsonObject obj:
                    return Object(obj, depth);
                case JsonArray array:
                    return Array(array, depth);
                default:
                    return Scalar(node.AsValue());
            }
        }

        private Outcome Object(JsonObject obj, int depth)
        {
            if (depth > SourceLimits.MaxDepth)
            {
                return Outcome.TooDeep;
            }

            var outcome = Add(1); // The opening brace; each member adds its separator or the closing brace.
            var members = 0;
            try
            {
                // Enumerated in place: nothing is copied (a lazily parsed object is expanded here, see the remarks).
                foreach (var (name, value) in obj)
                {
                    members++;
                    outcome = outcome == Outcome.Fits ? Add(4) : outcome; // The quotes, the colon and a separator.
                    outcome = outcome == Outcome.Fits ? Text(name.AsSpan()) : outcome;
                    outcome = outcome == Outcome.Fits ? Node(value, depth + 1) : outcome;
                    if (outcome != Outcome.Fits)
                    {
                        return outcome;
                    }
                }
            }
            catch (ArgumentException) when (members == 0)
            {
                // Duplicate names in parsed text: the object cannot be expanded. Its parsed form is written to a
                // buffer that caps committed bytes, and read back.
                Bytes--; // The brace is counted again when read back.
                _values--; // So is the object itself.
                return Unexpandable(obj, depth);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return Outcome.Unreadable; // A member name that is not well-formed: the size cannot be established.
            }

            return members == 0 ? Add(1) : outcome;
        }

        private Outcome Unexpandable(JsonObject obj, int depth)
        {
            var buffer = new BoundedBuffer(SourceLimits.MaxSourceBytes - Bytes);
            try
            {
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    obj.WriteTo(writer);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or JsonException)
            {
                return buffer.Exceeded ? Outcome.TooLarge : Outcome.Unreadable;
            }

            return Utf8(buffer.WrittenSpan, depth);
        }

        private Outcome Array(JsonArray array, int depth)
        {
            if (depth > SourceLimits.MaxDepth)
            {
                return Outcome.TooDeep;
            }

            var outcome = Add(1); // The opening bracket; each item adds its separator or the closing bracket.
            var items = 0;
            foreach (var item in array)
            {
                items++;
                outcome = outcome == Outcome.Fits ? Add(1) : outcome;
                outcome = outcome == Outcome.Fits ? Node(item, depth + 1) : outcome;
                if (outcome != Outcome.Fits)
                {
                    return outcome;
                }
            }

            return items == 0 ? Add(1) : outcome;
        }

        private Outcome Scalar(JsonValue value)
        {
            if (value.TryGetValue<JsonElement>(out var element))
            {
                // Parsed: its raw UTF-8, read in place. A string is scanned between its quotes; another scalar is written
                // as is; a parsed object or array wrapped as a value is opaque.
                var raw = JsonMarshal.GetRawUtf8Value(element);
                return element.ValueKind switch
                {
                    JsonValueKind.String => Add(2) == Outcome.Fits ? RawText(raw[1..^1]) : Outcome.TooLarge,
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => Add(raw.Length),
                    _ => Outcome.Unreadable,
                };
            }

            // A CLR value is read, never serialized (see SourceScalar); one that is not a JSON scalar is opaque.
            if (!SourceScalar.TryRead(value, out var scalar))
            {
                return Outcome.Unreadable;
            }

            return scalar.Kind switch
            {
                JsonValueKind.String => Add(2) == Outcome.Fits ? Text(scalar.Text.AsSpan()) : Outcome.TooLarge,
                JsonValueKind.True => Add(4),
                JsonValueKind.False => Add(5),
                _ => Add(scalar.Text!.Length),
            };
        }

        // UTF-16 text, as the writer escapes it. A lone surrogate is written as the escaped replacement character.
        private Outcome Text(ReadOnlySpan<char> text)
        {
            while (!text.IsEmpty)
            {
                var length = Rune.DecodeFromUtf16(text, out var rune, out var consumed) == OperationStatus.Done ? EscapedLength(rune) : 6;
                if (Add(length) != Outcome.Fits)
                {
                    return Outcome.TooLarge;
                }

                text = text[consumed..];
            }

            return Outcome.Fits;
        }

        // The raw UTF-8 of a parsed name or string, still JSON-escaped: each character is unescaped as it is scanned and
        // counted as the writer would escape it again.
        private Outcome RawText(ReadOnlySpan<byte> raw)
        {
            while (!raw.IsEmpty)
            {
                int length, consumed;
                if (raw[0] != (byte)'\\')
                {
                    length = Rune.DecodeFromUtf8(raw, out var rune, out consumed) == OperationStatus.Done ? EscapedLength(rune) : 6;
                }
                else if (raw[1] != (byte)'u')
                {
                    consumed = 2;
                    length = EscapedLength(new Rune(raw[1] switch { (byte)'b' => '\b', (byte)'f' => '\f', (byte)'n' => '\n', (byte)'r' => '\r', (byte)'t' => '\t', var other => (char)other }));
                }
                else
                {
                    var high = Hex(raw.Slice(2, 4));
                    consumed = 6;
                    if (char.IsHighSurrogate(high) && raw.Length >= 12 && raw[6] == (byte)'\\' && raw[7] == (byte)'u' && char.IsLowSurrogate(Hex(raw.Slice(8, 4))))
                    {
                        consumed = 12;
                        length = EscapedLength(new Rune(high, Hex(raw.Slice(8, 4))));
                    }
                    else
                    {
                        length = char.IsSurrogate(high) ? 6 : EscapedLength(new Rune(high));
                    }
                }

                if (Add(length) != Outcome.Fits)
                {
                    return Outcome.TooLarge;
                }

                raw = raw[consumed..];
            }

            return Outcome.Fits;
        }

        // Four hexadecimal digits the parser has already validated.
        private static char Hex(ReadOnlySpan<byte> digits) => System.Buffers.Text.Utf8Parser.TryParse(digits, out ushort value, out _, 'X') ? (char)value : '\uFFFD';

        // Counts one JSON value before it is visited.
        private Outcome Value() => ++_values > SourceLimits.MaxNodes ? Outcome.TooManyValues : Outcome.Fits;

        private Outcome Add(long bytes)
        {
            Bytes += bytes;
            return Bytes > SourceLimits.MaxSourceBytes ? Outcome.TooLarge : Outcome.Fits;
        }
    }

    // The writer requests contiguous scratch space; only Advance says how much JSON it emitted.
    private sealed class BoundedBuffer(long limit) : IBufferWriter<byte>
    {
        // Utf8JsonWriter asks for at least 256 bytes initially, then 4 KiB when growing.
        private const int WriterBlock = 4096;
        private byte[] _buffer = new byte[256];
        private int _written;

        public bool Exceeded { get; private set; }

        public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _written);

        public void Advance(int count)
        {
            if (count > limit - _written)
            {
                throw TooLarge();
            }

            _written += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0) => Room(sizeHint);

        public Span<byte> GetSpan(int sizeHint = 0) => Room(sizeHint).Span;

        private Memory<byte> Room(int sizeHint)
        {
            // Bound scratch separately: allow the writer's block and worst-case sixfold escaping of the remaining text.
            var needed = Math.Max(sizeHint, 1);
            if (needed > WriterBlock + (6 * (limit - _written)))
            {
                throw TooLarge();
            }

            if (_buffer.Length - _written < needed)
            {
                System.Array.Resize(ref _buffer, Math.Max(Math.Min(_buffer.Length * 2, SourceLimits.MaxSourceBytes), _written + needed));
            }

            return _buffer.AsMemory(_written);
        }

        private InvalidOperationException TooLarge()
        {
            Exceeded = true;
            return new InvalidOperationException("The measured JSON exceeds its size limit.");
        }
    }
}
