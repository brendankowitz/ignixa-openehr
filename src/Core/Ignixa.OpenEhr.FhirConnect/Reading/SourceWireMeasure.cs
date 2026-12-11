// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Measures the supplied JSON before anything reads it, the way the Bundle writer measures a supplied entry
/// (<c>SuppliedWireCheck</c>): it is written with System.Text.Json's default writer (non-ASCII and HTML-sensitive
/// characters escaped, no indentation) at most <see cref="SourceLimits.MaxDepth"/> containers deep, into a sink that
/// keeps nothing. Parsed input the caller has not expanded is written from its parsed form, without materializing it.
/// Unlike the writer's sink, this one counts exactly, so a source of exactly <see cref="SourceLimits.MaxSourceBytes"/>
/// is read and one byte more is not; it stops once more than the limit is written, and refuses a single token whose
/// smallest form is already larger, so neither its work nor its buffer grows with the input past the limit.
/// </summary>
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

        /// <summary>A value without a JSON form (a non-finite or unsupported CLR value).</summary>
        Unreadable,
    }

    public static Outcome Measure(JsonNode node)
    {
        var sink = new CountingSink(SourceLimits.MaxSourceBytes);
        using var writer = new Utf8JsonWriter(sink, new JsonWriterOptions { MaxDepth = SourceLimits.MaxDepth });
        try
        {
            node.WriteTo(writer);
            writer.Flush();
            return sink.Written > SourceLimits.MaxSourceBytes ? Outcome.TooLarge : Outcome.Fits;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return sink.Exceeded ? Outcome.TooLarge
                : writer.CurrentDepth >= SourceLimits.MaxDepth ? Outcome.TooDeep
                : Outcome.Unreadable;
        }
    }

    // Discards what is written. The writer asks for room before it writes a token; the request is refused once more
    // than the limit was committed, or when it is for a token at least six times the limit (the writer asks for six bytes
    // per character, the most escaping can take), so the sink never grows past that.
    private sealed class CountingSink(long limit) : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[4096];

        public long Written { get; private set; }

        public bool Exceeded { get; private set; }

        public void Advance(int count) => Written += count;

        public Memory<byte> GetMemory(int sizeHint = 0) => GetBuffer(sizeHint);

        public Span<byte> GetSpan(int sizeHint = 0) => GetBuffer(sizeHint);

        private byte[] GetBuffer(int sizeHint)
        {
            if (Written > limit || sizeHint / 6 > limit)
            {
                Exceeded = true;
                throw new InvalidOperationException("The source JSON exceeds its size limit.");
            }

            if (sizeHint > _buffer.Length)
            {
                _buffer = new byte[sizeHint];
            }

            return _buffer;
        }
    }
}
