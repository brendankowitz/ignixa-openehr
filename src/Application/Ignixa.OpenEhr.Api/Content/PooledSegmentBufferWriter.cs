// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// An <see cref="IBufferWriter{T}"/> over arrays rented from <see cref="ArrayPool{T}.Shared"/> and chained as segments
/// instead of grown and copied: what is written is never moved, and a segment is larger than 64 KiB, so on the large
/// object heap, only when one <see cref="GetMemory"/> asks for more. Read what was written as
/// <see cref="WrittenSequence"/>; <see cref="Dispose"/> returns the arrays, after which a sequence read before must not
/// be used. Not thread-safe.
/// </summary>
internal sealed class PooledSegmentBufferWriter : IBufferWriter<byte>, IDisposable
{
    // 64 KiB: the pool hands out exactly this size, and it is under the 85,000-byte large object threshold.
    private const int SegmentSize = 64 * 1024;

    private Segment? _first;
    private Segment? _last;

    /// <summary>What has been written so far, in order.</summary>
    public ReadOnlySequence<byte> WrittenSequence =>
        _first is null ? ReadOnlySequence<byte>.Empty : new ReadOnlySequence<byte>(_first, 0, _last!, _last!.Memory.Length);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException"><paramref name="count"/> is more than the last memory handed out.</exception>
    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > Free(_last))
        {
            throw new InvalidOperationException("Cannot advance past the end of the memory returned by GetMemory or GetSpan.");
        }

        _last?.Advance(count);
    }

    /// <inheritdoc />
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        int needed = Math.Max(sizeHint, 1);
        if (Free(_last) < needed)
        {
            byte[] array = ArrayPool<byte>.Shared.Rent(Math.Max(needed, SegmentSize));
            _last = _last is null ? _first = new Segment(array, runningIndex: 0) : _last.Append(array);
        }

        return _last!.Array.AsMemory(_last.Memory.Length);
    }

    /// <inheritdoc />
    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;

    /// <summary>Returns every rented array to the pool and empties the writer.</summary>
    public void Dispose()
    {
        for (Segment? segment = _first; segment is not null; segment = (Segment?)segment.Next)
        {
            ArrayPool<byte>.Shared.Return(segment.Array);
        }

        _first = null;
        _last = null;
    }

    private static int Free(Segment? segment) => segment is null ? 0 : segment.Array.Length - segment.Memory.Length;

    // A rented array whose Memory is its written part. A segment's running index is the total written length before it;
    // only the last segment is written to, so the preceding segment's length is final when the next one is appended.
    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(byte[] array, long runningIndex)
        {
            Array = array;
            Memory = array.AsMemory(0, 0);
            RunningIndex = runningIndex;
        }

        public byte[] Array { get; }

        public void Advance(int count) => Memory = Array.AsMemory(0, Memory.Length + count);

        public Segment Append(byte[] array)
        {
            var next = new Segment(array, RunningIndex + Memory.Length);
            Next = next;

            return next;
        }
    }
}
