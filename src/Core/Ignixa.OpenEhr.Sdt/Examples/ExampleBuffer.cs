// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// The growable buffer an example's field values are encoded into. Its hard allocation bound is the encoded cap plus
/// <see cref="Slack"/> (8 KiB): a request for room past that bound is refused (<c>output-limit</c>) before anything is
/// allocated for it. Separately, the writer's largest single request is 4,608 bytes (<see cref="Segment"/>), so every
/// request is granted while the bytes written are at or below the cap; the cap itself is checked exactly by the caller
/// after each write. Call-local.
/// </summary>
internal sealed class ExampleBuffer(int limit) : IBufferWriter<byte>
{
    /// <summary>
    /// The characters of a string value written at once. For an escaped segment the JSON writer reserves 3 bytes for each
    /// character of its escaped form, which is up to 6 characters (<c>\uXXXX</c>) for each character written: 256 × 6 × 3 =
    /// 4,608 bytes, the writer's largest single request, whatever the characters.
    /// </summary>
    public const int Segment = 256;

    /// <summary>
    /// The room past the cap the buffer may allocate, so the hard bound is the cap plus 8 KiB. It exceeds the writer's
    /// largest single request, an escaped segment's 4,608 bytes (its own growth asks for 4 KiB).
    /// </summary>
    private const int Slack = 8 * 1024;

    private readonly long _bound = (long)limit + Slack;
    private byte[] _buffer = [];
    private int _written;

    /// <summary>Gets the bytes written so far. The buffer is not reused, so the memory stays valid.</summary>
    public ReadOnlyMemory<byte> WrittenMemory => _buffer.AsMemory(0, _written);

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _buffer.Length - _written);
        _written += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Ensure(sizeHint);
        return _buffer.AsMemory(_written);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Ensure(sizeHint);
        return _buffer.AsSpan(_written);
    }

    private void Ensure(int sizeHint)
    {
        long needed = (long)_written + Math.Max(sizeHint, 1);
        if (needed <= _buffer.Length)
        {
            return;
        }

        if (needed > _bound)
        {
            throw SdtLedger.Exceeded(SdtIssueCodes.OutputLimit, ordinal: null);
        }

        Array.Resize(ref _buffer, (int)Math.Min(_bound, Math.Max(needed, 2L * _buffer.Length)));
    }
}
