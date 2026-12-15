// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 9: <see cref="DeterministicFhirResourceIds"/> gives a resource the lower-case, unpadded RFC 4648 base32 text of
/// the SHA-256 of its versioned object uid, mapping name and occurrence key, each prefixed with its UTF-8 length; the
/// same for every revision of a composition, and none without a uid. The expected id was computed independently
/// (Python <c>hashlib</c> and <c>base64.b32encode</c>).
/// </summary>
public sealed class DeterministicFhirResourceIdsTests
{
    private const string ObjectUid = "8849182c-82ad-4088-a07f-48ead4180515";
    private const string Mapping = "blood_pressure/blood_pressure/";

    [Fact]
    public void GivenAFixedRequest_WhenAnIdIsAssigned_ThenItIsThePinnedBase32TextWithoutAFullUrl()
    {
        ResourceIdentity identity = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::ignixa-openehr::1", Mapping, "/content[1]#1"))
            .ShouldNotBeNull();

        identity.ShouldBe(new ResourceIdentity("jqjr5cbxzgxmiycv6shycclneweyny3xmrjlad24ofjs4qhudthq", null));
    }

    [Fact]
    public void GivenAnotherOccurrence_WhenAnIdIsAssigned_ThenItIsAnotherPinnedId()
    {
        ResourceIdentity? identity = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::ignixa-openehr::1", Mapping, "/content[1]#2"));

        identity.ShouldNotBeNull().LogicalId.ShouldBe("lcm4nvzhdvm5coqfuw3lvx2pzduawwopxdoixbmhv46fxenp3i4q");
    }

    [Fact]
    public void GivenAnotherRevisionOrSystemOfTheSameObject_WhenAnIdIsAssigned_ThenItIsTheSame()
    {
        string first = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::ignixa-openehr::1", Mapping, "/content[1]#1"))!.LogicalId;

        string later = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::other.example::7", Mapping, "/content[1]#1"))!.LogicalId;

        later.ShouldBe(first);
    }

    [Fact]
    public void GivenFieldsWhoseConcatenationIsEqual_WhenIdsAreAssigned_ThenTheyDiffer()
    {
        string left = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::s::1", "ab", "c"))!.LogicalId;

        string right = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::s::1", "a", "bc"))!.LogicalId;

        right.ShouldNotBe(left);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(ObjectUid)]
    public void GivenACompositionUidThatIsNoVersionUid_WhenAnIdIsRequested_ThenThereIsNone(string? compositionUid)
    {
        DeterministicFhirResourceIds.For(new ResourceIdRequest(compositionUid, Mapping, "/content[1]#1")).ShouldBeNull();
    }
}
