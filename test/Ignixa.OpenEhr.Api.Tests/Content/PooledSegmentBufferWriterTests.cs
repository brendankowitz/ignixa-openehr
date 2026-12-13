// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using Ignixa.OpenEhr.Api.Content;

namespace Ignixa.OpenEhr.Api.Tests.Content;

public sealed class PooledSegmentBufferWriterTests
{
    [Fact]
    public void GivenNothingWritten_WhenRead_ThenTheSequenceIsEmpty()
    {
        using var writer = new PooledSegmentBufferWriter();

        writer.WrittenSequence.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void GivenWritesBeyondOneSegment_WhenRead_ThenTheSequenceHoldsEveryByteInOrderAcrossSegments()
    {
        byte[] content = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251))];
        using var writer = new PooledSegmentBufferWriter();

        for (int start = 0; start < content.Length; start += 1000)
        {
            content.AsSpan(start, 1000).CopyTo(writer.GetSpan(1000));
            writer.Advance(1000);
        }

        ReadOnlySequence<byte> written = writer.WrittenSequence;
        written.IsSingleSegment.ShouldBeFalse();
        written.ToArray().ShouldBe(content);
    }

    [Fact]
    public void GivenASizeHintLargerThanASegment_WhenGetMemory_ThenAtLeastThatMuchIsReturnedAfterWhatWasWritten()
    {
        using var writer = new PooledSegmentBufferWriter();
        writer.GetSpan()[0] = 1;
        writer.Advance(1);

        Memory<byte> memory = writer.GetMemory(200_000);
        memory.Span[..200_000].Fill(2);
        writer.Advance(200_000);

        byte[] written = writer.WrittenSequence.ToArray();
        written.Length.ShouldBe(200_001);
        written[0].ShouldBe((byte)1);
        written.Skip(1).ShouldAllBe(value => value == 2);
    }

    [Fact]
    public void GivenAnAdvancePastTheMemoryHandedOut_WhenAdvance_ThenThrows()
    {
        using var writer = new PooledSegmentBufferWriter();
        int length = writer.GetMemory().Length;

        Should.Throw<InvalidOperationException>(() => writer.Advance(length + 1));
    }

    [Fact]
    public void GivenNoMemoryHandedOut_WhenAdvance_ThenThrows()
    {
        using var writer = new PooledSegmentBufferWriter();

        Should.Throw<InvalidOperationException>(() => writer.Advance(1));
    }

    [Fact]
    public void GivenWrittenBytes_WhenDisposed_ThenTheWriterIsEmpty()
    {
        var writer = new PooledSegmentBufferWriter();
        writer.GetSpan()[0] = 1;
        writer.Advance(1);

        writer.Dispose();

        writer.WrittenSequence.IsEmpty.ShouldBeTrue();
    }
}
