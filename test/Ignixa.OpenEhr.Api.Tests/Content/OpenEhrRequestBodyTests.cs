// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Content;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Content;

public sealed class OpenEhrRequestBodyTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task GivenABodyWithinTheLimit_WhenRead_ThenAllItsBytesAreReturned(int length)
    {
        byte[] content = [.. Enumerable.Range(0, length).Select(i => (byte)i)];
        HttpRequest request = Request(new MemoryStream(content));

        byte[]? read = await OpenEhrRequestBody.ReadAsync(request, maxBytes: 100, CancellationToken.None);

        read.ShouldBe(content);
    }

    [Fact]
    public async Task GivenABodyOverTheLimit_WhenRead_ThenNullAndAtMostOneByteBeyondTheLimitIsRead()
    {
        var stream = new CountingStream(totalLength: 10_000_000);
        HttpRequest request = Request(stream);

        byte[]? read = await OpenEhrRequestBody.ReadAsync(request, maxBytes: 1000, CancellationToken.None);

        read.ShouldBeNull();
        stream.BytesRead.ShouldBe(1001);
    }

    [Fact]
    public async Task GivenADeclaredContentLengthOverTheLimit_WhenRead_ThenNullWithoutReadingTheBody()
    {
        var stream = new CountingStream(totalLength: 2000);
        HttpRequest request = Request(stream);
        request.ContentLength = 2000;

        byte[]? read = await OpenEhrRequestBody.ReadAsync(request, maxBytes: 1000, CancellationToken.None);

        read.ShouldBeNull();
        stream.BytesRead.ShouldBe(0);
    }

    // The declared length is the client's claim, not bytes received, so it must not size the buffer. The stream completes
    // every read synchronously, so the whole read runs, and allocates, on this thread.
    [Fact]
    public async Task GivenALargeDeclaredContentLengthAndAShortBody_WhenRead_ThenTheDeclaredLengthIsNotAllocated()
    {
        const int declared = 64 * 1024 * 1024;
        HttpRequest request = Request(new CountingStream(totalLength: 10));
        request.ContentLength = declared;

        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[]? read = await OpenEhrRequestBody.ReadAsync(request, maxBytes: declared, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        read.ShouldNotBeNull().Length.ShouldBe(10);
        allocated.ShouldBeLessThan(1024 * 1024);
    }

    [Fact]
    public async Task GivenABodyLongerThanTheInitialBuffer_WhenRead_ThenTheBufferGrowsToHoldAllOfIt()
    {
        const int length = 1_000_000;
        byte[] content = [.. Enumerable.Range(0, length).Select(i => (byte)(i % 251))];
        HttpRequest request = Request(new MemoryStream(content));
        request.ContentLength = length;

        byte[]? read = await OpenEhrRequestBody.ReadAsync(request, maxBytes: length, CancellationToken.None);

        read.ShouldBe(content);
    }

    [Fact]
    public async Task GivenACanceledToken_WhenRead_ThenThrows()
    {
        HttpRequest request = Request(new CountingStream(totalLength: 10));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => OpenEhrRequestBody.ReadAsync(request, maxBytes: 100, cts.Token));
    }

    private static HttpRequest Request(Stream body)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = body;

        return context.Request;
    }

    // A forward-only stream of zeros that records how many bytes were handed out.
    private sealed class CountingStream(long totalLength) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int count = (int)Math.Min(buffer.Length, totalLength - BytesRead);
            buffer[..count].Clear();
            BytesRead += count;

            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return ValueTask.FromResult(Read(buffer.Span));
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
