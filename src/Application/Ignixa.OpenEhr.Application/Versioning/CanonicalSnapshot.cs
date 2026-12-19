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
/// The canonical JSON of one content root, taken once under a hard byte ceiling: the one representation a write that
/// takes it plans from (<see cref="Read{T}"/> gives the plan its copy, so the plan does not serialize the content again)
/// and digests (<see cref="Digest"/>). The writer refuses as soon as the ceiling is passed, so a small graph that repeats
/// one long value is never written out whole. Immutable; a read returns a new graph every time.
/// </summary>
/// <remarks>
/// The JSON is written twice through one reusable scratch array: first only measured, then copied into an array of exactly
/// its length, which the snapshot owns. Neither the JSON nor its copy grows or is cloned, so taking a snapshot holds at most
/// the JSON itself (never more than the ceiling) plus one scratch array, which is the larger of 4 KiB and the writer's
/// largest single request (one value's worst-case encoding). A request larger than the scratch array replaces it, and the
/// old array is unreachable before the new one is allocated (see <see cref="ScratchBufferWriter"/>). A refused graph
/// costs only the scratch array. The price is serializing twice; the readers (<see cref="OpenEhrJson"/>'s and
/// <see cref="JsonDocument"/>'s) need the JSON contiguous, which rules out chunks.
/// </remarks>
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
        using var measure = new ScratchBufferWriter(maxBytes, target: null, scratch: null);
        try
        {
            Write(measure, content);
        }
        catch (InvalidOperationException) when (measure.Passed)
        {
            return new OpenEhrProblem.Unprocessable([TooLarge]);
        }
        catch (OpenEhrJsonException ex)
        {
            return new OpenEhrProblem.Unprocessable([$"{ContentSnapshot.SafeJsonPath(ex.JsonPath)}: the content cannot be represented in canonical JSON."]);
        }

        // The same graph writes the same bytes again, now into an array of exactly their length. A graph changed between the
        // passes breaks that, and is the caller's bug: the new ceiling refuses more bytes, and fewer are caught here.
        byte[] utf8 = new byte[measure.Written];
        using var fill = new ScratchBufferWriter(utf8.Length, utf8, measure.Scratch);
        Write(fill, content);
        if (fill.Written != utf8.Length)
        {
            throw new InvalidOperationException("The content changed while its canonical JSON was being taken.");
        }

        return new CanonicalSnapshot(utf8);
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

    private static void Write(ScratchBufferWriter buffer, Locatable content)
    {
        using var writer = new Utf8JsonWriter(buffer, WriterOptions);
        OpenEhrJson.Serialize(writer, content);
    }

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
    /// An <see cref="IBufferWriter{T}"/> over one reusable scratch array: each advance counts its bytes and, when there is a
    /// target, copies them into it right after those already written. An advance that would take it past its ceiling is
    /// refused, with <see cref="InvalidOperationException"/> and <see cref="Passed"/> set, and so is everything after it;
    /// nothing past the ceiling is counted or copied. A request larger than the scratch array (one value's worst-case
    /// encoding, which the writer asks for before it knows the actual length) replaces it with one of exactly that size;
    /// the IBufferWriter contract has the writer request a buffer again after every advance, so nothing is pending in the
    /// array it replaces.
    /// </summary>
    /// <remarks>
    /// It is also the <see cref="MemoryManager{T}"/> behind every <see cref="Memory{T}"/> it hands out, so that memory
    /// refers to this writer and not to the array. <see cref="Utf8JsonWriter"/> keeps the memory it last got until
    /// <see cref="GetMemory"/> returns its replacement; were that memory the array itself, the old array would still be live
    /// while the larger one is allocated. As it is, the old array is unreachable once dropped, and at most one scratch array
    /// is live at any time. The memory is never pinned (<see cref="Pin"/> refuses), and disposing it releases nothing.
    /// </remarks>
    internal sealed class ScratchBufferWriter(int maxBytes, byte[]? target, byte[]? scratch) : MemoryManager<byte>, IBufferWriter<byte>
    {
        private byte[] _scratch = scratch ?? new byte[4096];

        // The part of the scratch array handed out and not yet advanced over.
        private int _offset;
        private int _available;

        /// <summary>Gets a value indicating whether more than the ceiling was written.</summary>
        public bool Passed { get; private set; }

        /// <summary>Gets the number of bytes written, never more than the ceiling.</summary>
        public int Written { get; private set; }

        /// <summary>Gets the scratch array, for a later pass to reuse.</summary>
        public byte[] Scratch => _scratch;

        internal Func<int, byte[]> AllocateScratch { get; set; } = static size => new byte[size];

        public void Advance(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            ThrowIfPassed();
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _available);
            if (count > maxBytes - Written)
            {
                Pass();
            }

            if (target is not null)
            {
                _scratch.AsSpan(_offset, count).CopyTo(target.AsSpan(Written));
            }

            Written += count;
            _offset += count;
            _available -= count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Reserve(sizeHint);
            return CreateMemory(_available);
        }

        Span<byte> IBufferWriter<byte>.GetSpan(int sizeHint)
        {
            Reserve(sizeHint);
            return _scratch.AsSpan(0, _available);
        }

        /// <summary>Returns the current scratch array, which every memory this writer handed out refers to.</summary>
        public override Span<byte> GetSpan() => _scratch;

        /// <inheritdoc/>
        public override MemoryHandle Pin(int elementIndex = 0) =>
            throw new NotSupportedException("The canonical JSON writer's scratch memory cannot be pinned.");

        /// <inheritdoc/>
        public override void Unpin()
        {
            // Nothing is ever pinned.
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            // The scratch array is managed memory; there is nothing to release.
        }

        private void Reserve(int sizeHint)
        {
            ThrowIfPassed();
            int needed = Math.Max(sizeHint, 1);
            if (needed > _scratch.Length)
            {
                if (needed > Array.MaxLength)
                {
                    Pass();
                }

                // Dropped before the larger one is allocated. The memory the caller still holds refers to this writer, not to
                // the old array, so the two arrays are never both live.
                _scratch = [];
                _scratch = AllocateScratch(needed);
            }

            _offset = 0;
            _available = _scratch.Length;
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
