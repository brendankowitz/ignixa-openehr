// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

/// <summary>
/// A read-only, non-seekable response body of <c>length</c> copies of one byte, produced on demand so its size is
/// unknown to the client. It counts what was read, so a test can prove a reader stopped early. With
/// <c>hangAtEnd</c> it never ends: once the bytes are spent, a read waits until its token is cancelled. With <c>failAtEnd</c>
/// the read after the last byte throws that exception, as a connection dropped mid-body would; with both, the hanging
/// read throws it when cancelled, as a socket aborted on cancellation would. With <c>ignoresToken</c> a hanging read never
/// ends at all, as a transport that does not observe cancellation would.
/// </summary>
internal sealed class GeneratedStream(long length, byte fill = (byte)' ', bool hangAtEnd = false, Exception? failAtEnd = null, bool ignoresToken = false) : Stream
{
    private readonly TaskCompletionSource _hanging = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public long BytesRead { get; private set; }

    /// <summary>Completes when a read has started waiting at the end of a <c>hangAtEnd</c> stream.</summary>
    public Task Hanging => _hanging.Task;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int count = (int)Math.Min(buffer.Length, length - BytesRead);
        if (count == 0 && hangAtEnd)
        {
            _hanging.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ignoresToken ? CancellationToken.None : cancellationToken);
            }
            catch (OperationCanceledException) when (failAtEnd is not null)
            {
                throw failAtEnd;
            }
        }

        if (count == 0 && failAtEnd is not null)
        {
            throw failAtEnd;
        }

        buffer.Span[..count].Fill(fill);
        BytesRead += count;
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count)
        => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
