// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The canonical JSON of one content root, written once under a hard byte ceiling: the one representation a write that
/// takes it plans from (<see cref="Read{T}"/> gives the plan its copy, so the content is not serialized a second time) and
/// digests (<see cref="Digest"/>). The writer refuses as soon as the ceiling is passed, so a small graph that repeats one
/// long value is never written out whole. Immutable; a read returns a new graph every time.
/// </summary>
internal sealed class CanonicalSnapshot
{
    /// <summary>The <see cref="OpenEhrProblem.Unprocessable"/> error of content whose canonical JSON is larger than the ceiling.</summary>
    public const string TooLarge = "/: the content's canonical JSON is larger than the server takes for one composition.";

    // The writer nests at most 256 levels (OpenEhrJson's limit), and every level is one JSON container.
    private const int MaxDepth = 256;

    // OpenEhrJson.Serialize(object)'s encoder, so the bytes are the content's canonical JSON as stored.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = MaxDepth };

    private readonly byte[] _utf8;

    private CanonicalSnapshot(byte[] utf8) => _utf8 = utf8;

    /// <summary>
    /// Writes the canonical JSON of <paramref name="content"/>, refusing it with <see cref="TooLarge"/> as soon as it passes
    /// <paramref name="maxBytes"/>; content with no canonical JSON form is refused as planning refuses it, by where the
    /// problem is and never what the data is. Both are <see cref="OpenEhrProblem.Unprocessable"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The CLR type of <paramref name="content"/> is not a registered RM type.</exception>
    public static OpenEhrResult<CanonicalSnapshot> Of(Locatable content, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        var buffer = new BoundedBufferWriter(maxBytes);
        try
        {
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            {
                OpenEhrJson.Serialize(writer, content);
            }
        }
        catch (InvalidOperationException) when (buffer.Passed)
        {
            return new OpenEhrProblem.Unprocessable([TooLarge]);
        }
        catch (OpenEhrJsonException ex)
        {
            return new OpenEhrProblem.Unprocessable([$"{ContentSnapshot.SafeJsonPath(ex.JsonPath)}: the content cannot be represented in canonical JSON."]);
        }

        return new CanonicalSnapshot(buffer.ToArray());
    }

    /// <summary>
    /// Returns the SHA-256 of the content's canonical JSON with every object's members in ordinal order of their names: the
    /// writer emits an RM object's attributes in the order its type declares them, but a Hash's entries in the order its
    /// dictionary enumerates them, which depends on how the dictionary was filled. Two equal graphs therefore have one
    /// digest however their hashes were filled, and graphs that differ in any value, name or list order have different ones.
    /// </summary>
    public byte[] Digest()
    {
        using JsonDocument document = JsonDocument.Parse(_utf8, DocumentOptions);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, document.RootElement);
        return hash.GetHashAndReset();
    }

    /// <summary>Reads a new graph of the content from its canonical JSON.</summary>
    /// <exception cref="OpenEhrJsonException">The canonical JSON is not that of a <typeparamref name="T"/>.</exception>
    public T Read<T>()
        where T : Locatable => OpenEhrJson.Deserialize<T>(_utf8);

    // Feeds the value as JSON text with each object's members ordered by the raw (escaped) bytes of their names, which the
    // writer spells one way for one name; the raw tokens keep the text unambiguous.
    private static void Append(IncrementalHash hash, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                JsonProperty[] members = [.. element.EnumerateObject()];
                Array.Sort(members, static (a, b) =>
                    JsonMarshal.GetRawUtf8PropertyName(a).SequenceCompareTo(JsonMarshal.GetRawUtf8PropertyName(b)));
                hash.AppendData("{"u8);
                for (int i = 0; i < members.Length; i++)
                {
                    hash.AppendData(i == 0 ? "\""u8 : ",\""u8);
                    hash.AppendData(JsonMarshal.GetRawUtf8PropertyName(members[i]));
                    hash.AppendData("\":"u8);
                    Append(hash, members[i].Value);
                }

                hash.AppendData("}"u8);
                break;
            case JsonValueKind.Array:
                hash.AppendData("["u8);
                int index = 0;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    if (index++ > 0)
                    {
                        hash.AppendData(","u8);
                    }

                    Append(hash, item);
                }

                hash.AppendData("]"u8);
                break;
            default:
                hash.AppendData(JsonMarshal.GetRawUtf8Value(element));
                break;
        }
    }

    /// <summary>
    /// A growable buffer that refuses, with <see cref="InvalidOperationException"/> and <see cref="Passed"/> set, once more
    /// than its ceiling has been written; nothing is written after that. It grows by doubling up to the ceiling; a request
    /// past the ceiling (one value's worst-case encoding, which the writer asks for before it knows the actual length) gets
    /// exactly what it asks for, so memory stays within the ceiling plus the encoding of the largest single value.
    /// </summary>
    private sealed class BoundedBufferWriter(int maxBytes) : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[Math.Min(maxBytes, 4096)];
        private int _written;

        /// <summary>Gets a value indicating whether more than the ceiling was written.</summary>
        public bool Passed { get; private set; }

        public void Advance(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            ThrowIfPassed();
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _buffer.Length - _written);
            _written += count;
            if (_written > maxBytes)
            {
                Pass();
            }
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Reserve(sizeHint);
            return _buffer.AsMemory(_written);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Reserve(sizeHint);
            return _buffer.AsSpan(_written);
        }

        public byte[] ToArray() => _buffer.AsSpan(0, _written).ToArray();

        private void Reserve(int sizeHint)
        {
            ThrowIfPassed();
            long needed = (long)_written + Math.Max(sizeHint, 1);
            if (needed <= _buffer.Length)
            {
                return;
            }

            long size = Math.Max(needed, Math.Min(2L * _buffer.Length, maxBytes));
            if (size > Array.MaxLength)
            {
                Pass();
            }

            Array.Resize(ref _buffer, (int)size);
        }

        private void ThrowIfPassed()
        {
            if (Passed)
            {
                Pass();
            }
        }

        private void Pass()
        {
            Passed = true;
            throw new InvalidOperationException("The canonical JSON is larger than its ceiling.");
        }
    }
}
