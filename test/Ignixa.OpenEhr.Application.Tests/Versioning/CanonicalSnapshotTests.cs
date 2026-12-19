// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// <see cref="CanonicalSnapshot"/>: the canonical JSON of a content root written once under a hard byte ceiling, read back
/// as independent copies, with a digest that does not depend on the order a hash's entries were added in.
/// </summary>
public sealed class CanonicalSnapshotTests
{
    [Fact]
    public void GivenContentWithinTheCeiling_WhenSnapshotted_ThenEachReadIsAnIndependentCopyWithTheSameCanonicalJson()
    {
        Composition composition = OpenEhrTestRm.Composition();

        CanonicalSnapshot snapshot = CanonicalSnapshot.Of(composition, 1024 * 1024).Value;

        Composition first = snapshot.Read<Composition>();
        Composition second = snapshot.Read<Composition>();
        first.ShouldNotBeSameAs(composition);
        first.ShouldNotBeSameAs(second);
        OpenEhrJson.Serialize(first).ShouldBe(OpenEhrJson.Serialize(composition));
        first.Name!.Value = "Changed";
        second.Name!.Value.ShouldBe(composition.Name!.Value);
    }

    [Fact]
    public void GivenContentWhoseCanonicalJsonIsExactlyTheCeiling_WhenSnapshotted_ThenItIsTaken()
    {
        Composition composition = OpenEhrTestRm.Composition();
        int length = OpenEhrJson.SerializeToUtf8Bytes(composition).Length;

        CanonicalSnapshot.Of(composition, length).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void GivenContentWhoseCanonicalJsonIsOneByteOverTheCeiling_WhenSnapshotted_ThenTheFixedContentRefusal()
    {
        Composition composition = OpenEhrTestRm.Composition();
        int length = OpenEhrJson.SerializeToUtf8Bytes(composition).Length;

        OpenEhrResult<CanonicalSnapshot> snapshot = CanonicalSnapshot.Of(composition, length - 1);

        snapshot.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([CanonicalSnapshot.TooLarge]);
    }

    [Fact]
    public void GivenAGraphThatRepeatsOneLongValueFarPastTheCeiling_WhenSnapshotted_ThenRefusedWithoutWritingItAll()
    {
        // A few kilobytes of graph whose canonical JSON would be a gigabyte: every section shares one long name.
        var name = new DvText { Value = new string('x', 1024 * 1024) };
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content = [.. Enumerable.Range(0, 1024).Select(_ => new Section { ArchetypeNodeId = "at0001", Name = name })];
        long allocated = GC.GetAllocatedBytesForCurrentThread();

        OpenEhrResult<CanonicalSnapshot> snapshot = CanonicalSnapshot.Of(composition, 4 * 1024 * 1024);

        snapshot.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([CanonicalSnapshot.TooLarge]);
        (GC.GetAllocatedBytesForCurrentThread() - allocated).ShouldBeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public void GivenANearCeilingGraphOfManySmallValues_WhenSnapshotted_ThenItAllocatesOneCopyOfItsCanonicalJsonAndLittleMore()
    {
        // About 9 MB of canonical JSON in thousands of small, distinct values: no single value is large, so a growing buffer
        // that is copied on growth, or cloned at the end, shows up as whole extra multiples of the JSON.
        Composition composition = OpenEhrTestRm.Composition();
        composition.Content = [.. Enumerable.Range(0, 8 * 1024).Select(i => new Section
        {
            ArchetypeNodeId = "at0001",
            Name = new DvText { Value = $"{i:D8}{new string('x', 1016)}" },
        })];
        byte[] expected = OpenEhrJson.SerializeToUtf8Bytes(composition);
        long serializing = AllocatedBySerializing(composition);
        long allocated = GC.GetAllocatedBytesForCurrentThread();

        OpenEhrResult<CanonicalSnapshot> snapshot = CanonicalSnapshot.Of(composition, expected.Length);

        long used = GC.GetAllocatedBytesForCurrentThread() - allocated;
        snapshot.IsSuccess.ShouldBeTrue();

        // The serializer's own garbage for the measuring pass and the filling pass, the one array the snapshot keeps, and a
        // 4 KiB scratch span (with headroom for measurement noise): no buffer that grows by copying, no clone of the bytes.
        used.ShouldBeLessThan((2 * serializing) + expected.Length + (256 * 1024));
        OpenEhrJson.SerializeToUtf8Bytes(snapshot.Value.Read<Composition>()).ShouldBe(expected);
    }

    [Fact]
    public void GivenTwoGraphsThatDifferOnlyInTheOrderAHashsEntriesWereAdded_WhenDigested_ThenTheDigestsAreEqual()
    {
        GenericContentItem first = Item(("a", "1"), ("b", "2"));
        GenericContentItem second = Item(("b", "2"), ("a", "1"));
        OpenEhrJson.Serialize(first).ShouldNotBe(OpenEhrJson.Serialize(second));

        byte[] firstDigest = CanonicalSnapshot.Of(first, 1024 * 1024).Value.Digest();
        byte[] secondDigest = CanonicalSnapshot.Of(second, 1024 * 1024).Value.Digest();

        firstDigest.ShouldBe(secondDigest);
        firstDigest.Length.ShouldBe(32);
    }

    [Fact]
    public void GivenTwoGraphsThatDifferInAValue_WhenDigested_ThenTheDigestsDiffer()
    {
        byte[] first = CanonicalSnapshot.Of(Item(("a", "1")), 1024 * 1024).Value.Digest();
        byte[] second = CanonicalSnapshot.Of(Item(("a", "2")), 1024 * 1024).Value.Digest();
        byte[] third = CanonicalSnapshot.Of(Item(("b", "1")), 1024 * 1024).Value.Digest();

        first.ShouldNotBe(second);
        first.ShouldNotBe(third);
    }

    [Fact]
    public void GivenContentWithNoCanonicalJsonForm_WhenSnapshotted_ThenAContentRefusalThatQuotesNoValue()
    {
        Composition composition = OpenEhrTestRm.Composition();
        composition.Name = new DvText { Value = "secret \uD800 value" };

        OpenEhrResult<CanonicalSnapshot> snapshot = CanonicalSnapshot.Of(composition, 1024 * 1024);

        string error = snapshot.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem();
        error.ShouldBe("/name/value: the content cannot be represented in canonical JSON.");
    }

    [Fact]
    public void GivenTheWriterStillHoldsTheMemoryItLastGot_WhenTheScratchGrows_ThenTheOldArrayIsDeadBeforeAllocation()
    {
        // Utf8JsonWriter keeps the memory it last got until GetMemory returns its replacement, so a growth step must not
        // let that memory keep the old array alive next to the new one: at most one scratch array is live at any time.
        using var buffer = new CanonicalSnapshot.ScratchBufferWriter(int.MaxValue, target: null, scratch: null);
        Memory<byte> held = buffer.GetMemory(1024 * 1024);
        WeakReference replaced = WeakReferenceToScratch(buffer);
        WriteOneByte(buffer, held);
        bool? oldArrayAliveAtAllocation = null;
        buffer.AllocateScratch = size =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            oldArrayAliveAtAllocation = replaced.IsAlive;
            return new byte[size];
        };

        Memory<byte> grown = buffer.GetMemory(2 * 1024 * 1024);

        oldArrayAliveAtAllocation.ShouldBe(false);
        grown.Length.ShouldBeGreaterThanOrEqualTo(2 * 1024 * 1024);
        GC.KeepAlive(held);
    }

    // Outside the test's frame, so no local of the test keeps the scratch array alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference WeakReferenceToScratch(CanonicalSnapshot.ScratchBufferWriter buffer) => new(buffer.Scratch);

    // Writes and advances as the writer does, with the span it writes through in this frame and not the test's.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteOneByte(IBufferWriter<byte> buffer, Memory<byte> memory)
    {
        memory.Span[0] = (byte)'1';
        buffer.Advance(1);
    }

    // What serializing the graph once allocates by itself: the writer writes into one array that is reused, so only the
    // serializer's and the writer's own allocations count.
    private static long AllocatedBySerializing(Composition composition)
    {
        var discarding = new DiscardingBufferWriter();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        using (var writer = new Utf8JsonWriter(discarding, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            OpenEhrJson.Serialize(writer, composition);
        }

        return GC.GetAllocatedBytesForCurrentThread() - allocated;
    }

    private static GenericContentItem Item(params (string Key, string Value)[] details)
    {
        var otherDetails = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, string value) in details)
        {
            otherDetails.Add(key, value);
        }

        return new GenericContentItem { ArchetypeNodeId = "at0001", Name = new DvText { Value = "item" }, OtherDetails = otherDetails };
    }

    /// <summary>A buffer writer that hands out one array, larger when asked, and forgets what is written to it.</summary>
    private sealed class DiscardingBufferWriter : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[64 * 1024];

        public void Advance(int count)
        {
        }

        public Memory<byte> GetMemory(int sizeHint = 0) => Reserve(sizeHint);

        public Span<byte> GetSpan(int sizeHint = 0) => Reserve(sizeHint);

        private byte[] Reserve(int sizeHint) => sizeHint <= _buffer.Length ? _buffer : _buffer = new byte[sizeHint];
    }
}
