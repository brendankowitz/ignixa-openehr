// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// The growable buffer an example's field values are encoded into, which never grows past its bound: a request for
/// room beyond it is refused (<c>output-limit</c>) before anything is allocated for it. The bound is the encoded cap
/// plus <see cref="Slack"/>, more than the most one write the encoder makes may ask for, so no request is refused while
/// the bytes written are within the cap; the cap itself is checked exactly by the caller after each write. Call-local.
/// </summary>
internal sealed class ExampleBuffer(int limit) : IBufferWriter<byte>
{
    /// <summary>
    /// The characters of a string value written at once. For an escaped segment the JSON writer reserves 3 bytes for each
    /// character of its escaped form, which is up to 6 characters (<c>\uXXXX</c>) for each character written: up to
    /// 18 × 256 = 4,608 bytes, whatever the characters.
    /// </summary>
    public const int Segment = 256;

    /// <summary>
    /// The room beyond the cap the encoder may ask for: the writer commits at most a separator and an opening quote before
    /// it asks, then asks for its own growth (4 KiB) or one escaped segment's reservation (4,608 bytes), whichever is more.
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
