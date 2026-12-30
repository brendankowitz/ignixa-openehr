// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// A write-only stream that keeps at most a fixed number of bytes and throws <see cref="BodyLimitException"/> for the first
/// one more, so what is written to it is stopped there rather than buffered.
/// </summary>
internal sealed class BoundedBody(long limit) : Stream
{
    private const int ChunkSize = 16 * 1024;

    private readonly ArrayBufferWriter<byte> _buffer = new();

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Memory for the next read: never empty, and never for more than one byte past the limit.</summary>
    public Memory<byte> GetMemory()
    {
        int wanted = (int)Math.Min(ChunkSize, limit + 1 - _buffer.WrittenCount);
        return _buffer.GetMemory(wanted)[..wanted];
    }

    /// <summary>Keeps the first <paramref name="count"/> bytes of the last <see cref="GetMemory"/>.</summary>
    public void Advance(int count)
    {
        if (count > limit - _buffer.WrittenCount)
        {
            throw new BodyLimitException();
        }

        _buffer.Advance(count);
    }

    public byte[] ToArray() => _buffer.WrittenSpan.ToArray();

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length > limit - _buffer.WrittenCount)
        {
            throw new BodyLimitException();
        }

        _buffer.Write(buffer);
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
