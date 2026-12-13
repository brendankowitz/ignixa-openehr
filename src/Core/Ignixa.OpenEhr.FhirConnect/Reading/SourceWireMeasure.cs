// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Measures the supplied JSON before anything reads it, in the units the Bundle writer measures a supplied entry
/// (<c>SuppliedWireCheck</c>): the UTF-8 bytes System.Text.Json's default writer would emit (non-ASCII and HTML-sensitive
/// characters escaped, no indentation), and nesting in containers. Nothing is handed to the writer, and nothing is
/// expanded before it is counted: the walk counts each token as it scans it, a parsed name or string straight from its
/// raw UTF-8, so a huge or heavily escaped value is refused after at most the limit's worth of scanning and without a
/// buffer of its size. A container the caller parsed and has not expanded is walked in its parsed form, every member
/// included (also duplicate names, which no expanded object can hold), so no name is decoded and no item materialized.
/// The count is exact, so a source of exactly <see cref="SourceLimits.MaxSourceBytes"/> fits and one more byte does not.
/// When the size or depth cannot be established, the source is <see cref="Outcome.Unreadable"/>.
/// </summary>
/// <remarks>
/// System.Text.Json keeps a parsed container's form in a private field until the container is first expanded, and offers
/// no public way to read it without expanding; the walk reads that field with an <see cref="UnsafeAccessorAttribute"/>.
/// If a later System.Text.Json no longer has it, every source with a parsed container is refused (fail closed, and the
/// measure tests fail), never expanded unbounded. The parse itself, and a container the caller has already expanded,
/// cannot be bounded here: the caller must bound the size and depth of untrusted text before parsing it (the host bounds
/// the request body, design §3).
/// </remarks>
internal static class SourceWireMeasure
{
    /// <summary>What the measure found.</summary>
    public enum Outcome
    {
        /// <summary>Within both limits, and writable as JSON.</summary>
        Fits,

        /// <summary>More than <see cref="SourceLimits.MaxSourceBytes"/> bytes as written.</summary>
        TooLarge,

        /// <summary>Nested deeper than <see cref="SourceLimits.MaxDepth"/> containers.</summary>
        TooDeep,

        /// <summary>A value without a JSON form (a non-finite or unsupported CLR value), or a size that cannot be established.</summary>
        Unreadable,
    }

    public static Outcome Measure(JsonNode node) => Count(node).Outcome;

    /// <summary>Returns the outcome and, when it fits, the exact number of bytes the default writer would emit.</summary>
    internal static (Outcome Outcome, long Bytes) Count(JsonNode node)
    {
        var walk = new Walk();
        try
        {
            return (walk.Node(node, depth: 1), walk.Bytes);
        }
        catch (MissingMemberException)
        {
            return (Outcome.Unreadable, walk.Bytes); // The parsed form cannot be read without expanding it.
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_jsonElement")]
    private static extern ref JsonElement? ParsedObject(JsonObject node);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_jsonElement")]
    private static extern ref JsonElement? ParsedArray(JsonArray node);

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

    private sealed class Walk
    {
        public long Bytes { get; private set; }

        public Outcome Node(JsonNode? node, int depth)
        {
            switch (node)
            {
                case null:
                    return Add(4); // null
                case JsonObject obj:
                    return Object(obj, depth);
                case JsonArray array:
                    return Array(array, depth);
                default:
                    return Value(node.AsValue());
            }
        }

        private Outcome Object(JsonObject obj, int depth)
        {
            if (depth > SourceLimits.MaxDepth)
            {
                return Outcome.TooDeep;
            }

            if (ParsedObject(obj) is { } parsed)
            {
                return Element(parsed, depth);
            }

            List<KeyValuePair<string, JsonNode?>> members;
            try
            {
                members = [.. obj];
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                // An expanded object cannot hold duplicate names; an ill-formed one is not read by admission, but its
                // size is unknown, so the source is refused.
                return Outcome.Unreadable;
            }

            var outcome = Add(Math.Max(2, 1 + members.Count)); // The braces and the separating commas.
            foreach (var (name, value) in members)
            {
                outcome = outcome == Outcome.Fits ? Add(3) : outcome; // The quotes and the colon.
                outcome = outcome == Outcome.Fits ? Text(name.AsSpan()) : outcome;
                outcome = outcome == Outcome.Fits ? Node(value, depth + 1) : outcome;
                if (outcome != Outcome.Fits)
                {
                    return outcome;
                }
            }

            return outcome;
        }

        private Outcome Array(JsonArray array, int depth)
        {
            if (depth > SourceLimits.MaxDepth)
            {
                return Outcome.TooDeep;
            }

            if (ParsedArray(array) is { } parsed)
            {
                return Element(parsed, depth);
            }

            var outcome = Add(Math.Max(2, 1 + array.Count)); // The brackets and the separating commas.
            for (var i = 0; i < array.Count && outcome == Outcome.Fits; i++)
            {
                outcome = Node(array[i], depth + 1);
            }

            return outcome;
        }

        // A parsed container the caller has not expanded, measured from its parsed form token by token: nothing is
        // expanded or decoded, a name or string is scanned from its raw UTF-8 and stops at the limit, every member counts
        // (also duplicate names), and the first container past the depth limit stops the walk.
        private Outcome Element(JsonElement element, int depth)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    if (depth > SourceLimits.MaxDepth)
                    {
                        return Outcome.TooDeep;
                    }

                    var outcome = Add(1); // The opening brace; each member adds its separator or the closing brace.
                    var members = 0;
                    foreach (var property in element.EnumerateObject())
                    {
                        members++;
                        outcome = outcome == Outcome.Fits ? Add(4) : outcome; // The quotes, the colon and a separator.
                        outcome = outcome == Outcome.Fits ? RawText(JsonMarshal.GetRawUtf8PropertyName(property)) : outcome;
                        outcome = outcome == Outcome.Fits ? Element(property.Value, depth + 1) : outcome;
                        if (outcome != Outcome.Fits)
                        {
                            return outcome;
                        }
                    }

                    return members == 0 ? Add(1) : outcome;
                case JsonValueKind.Array:
                    if (depth > SourceLimits.MaxDepth)
                    {
                        return Outcome.TooDeep;
                    }

                    outcome = Add(1);
                    var items = 0;
                    foreach (var item in element.EnumerateArray())
                    {
                        items++;
                        outcome = outcome == Outcome.Fits ? Add(1) : outcome; // A separator, or the closing bracket.
                        outcome = outcome == Outcome.Fits ? Element(item, depth + 1) : outcome;
                        if (outcome != Outcome.Fits)
                        {
                            return outcome;
                        }
                    }

                    return items == 0 ? Add(1) : outcome;
                case JsonValueKind.String:
                    return Add(2) == Outcome.Fits ? RawText(JsonMarshal.GetRawUtf8Value(element)[1..^1]) : Outcome.TooLarge;
                case JsonValueKind.Null:
                    return Add(4);
                default:
                    return Add(JsonMarshal.GetRawUtf8Value(element).Length); // A number or a literal, written as parsed.
            }
        }

        private Outcome Value(JsonValue value)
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
                var length = Rune.DecodeFromUtf16(text, out var rune, out var consumed) == System.Buffers.OperationStatus.Done ? EscapedLength(rune) : 6;
                if (Add(length) != Outcome.Fits)
                {
                    return Outcome.TooLarge;
                }

                text = text[consumed..];
            }

            return Outcome.Fits;
        }

        // The raw UTF-8 of a parsed string, still JSON-escaped: each character is unescaped as it is scanned and counted
        // as the writer would escape it again.
        private Outcome RawText(ReadOnlySpan<byte> raw)
        {
            while (!raw.IsEmpty)
            {
                int length, consumed;
                if (raw[0] != (byte)'\\')
                {
                    length = Rune.DecodeFromUtf8(raw, out var rune, out consumed) == System.Buffers.OperationStatus.Done ? EscapedLength(rune) : 6;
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

        private Outcome Add(long bytes)
        {
            Bytes += bytes;
            return Bytes > SourceLimits.MaxSourceBytes ? Outcome.TooLarge : Outcome.Fits;
        }
    }
}
