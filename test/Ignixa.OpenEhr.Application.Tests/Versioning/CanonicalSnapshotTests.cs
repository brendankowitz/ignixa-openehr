// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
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

    private static GenericContentItem Item(params (string Key, string Value)[] details)
    {
        var otherDetails = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, string value) in details)
        {
            otherDetails.Add(key, value);
        }

        return new GenericContentItem { ArchetypeNodeId = "at0001", Name = new DvText { Value = "item" }, OtherDetails = otherDetails };
    }
}
