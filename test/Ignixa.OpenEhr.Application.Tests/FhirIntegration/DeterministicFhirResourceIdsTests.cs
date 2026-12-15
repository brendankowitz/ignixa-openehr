// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.FhirConnect;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 9: <see cref="DeterministicFhirResourceIds"/> gives a resource the lower-case, unpadded RFC 4648 base32 text of
/// the SHA-256 of its versioned object uid, mapping name and occurrence key, each prefixed with its UTF-8 length, and the
/// entry fullUrl <c>urn:uuid:</c> of an RFC 9562 version 8 UUID made from the first 16 bytes of the same digest; both the
/// same for every revision of a composition, and none without a uid. The expected id and fullUrl were computed
/// independently (Python <c>hashlib</c>, <c>base64.b32encode</c> and <c>uuid.UUID(bytes=...)</c> after setting the
/// version nibble to 8 and the variant bits to 10).
/// </summary>
public sealed partial class DeterministicFhirResourceIdsTests
{
    private const string ObjectUid = "8849182c-82ad-4088-a07f-48ead4180515";
    private const string OtherObjectUid = "0f9e7a61-3c2b-4d5e-9f80-1a2b3c4d5e6f";
    private const string Mapping = "blood_pressure/blood_pressure/";

    [Fact]
    public void GivenAFixedRequest_WhenAnIdIsAssigned_ThenItIsThePinnedBase32TextAndUrnUuidFullUrl()
    {
        ResourceIdentity identity = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::ignixa-openehr::1", Mapping, "/content[1]#1"))
            .ShouldNotBeNull();

        identity.ShouldBe(new ResourceIdentity(
            "jqjr5cbxzgxmiycv6shycclneweyny3xmrjlad24ofjs4qhudthq", "urn:uuid:4c131e88-37c9-8ec4-a055-f48f81096d25"));
    }

    [Fact]
    public void GivenAnotherOccurrence_WhenAnIdIsAssigned_ThenItIsAnotherPinnedIdAndFullUrl()
    {
        ResourceIdentity? identity = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::ignixa-openehr::1", Mapping, "/content[1]#2"));

        identity.ShouldBe(new ResourceIdentity(
            "lcm4nvzhdvm5coqfuw3lvx2pzduawwopxdoixbmhv46fxenp3i4q", "urn:uuid:5899c6d7-271d-89d1-ba05-a5b6badf4fc8"));
    }

    [Theory]
    [InlineData(ObjectUid, "/content[1]#1")]
    [InlineData(ObjectUid, "/content[1]#2")]
    [InlineData(OtherObjectUid, "/content[1]#1")]
    [InlineData(OtherObjectUid, "/content[3]/items[2]#17")]
    public void GivenARequest_WhenAFullUrlIsAssigned_ThenItIsALowerCaseUrnUuidOfVersion8AndTheRfcVariant(string objectUid, string occurrenceKey)
    {
        string fullUrl = DeterministicFhirResourceIds.For(new ResourceIdRequest(objectUid + "::s::1", Mapping, occurrenceKey))!.FullUrl.ShouldNotBeNull();

        UrnUuid().IsMatch(fullUrl).ShouldBeTrue();
        var uuid = Guid.ParseExact(fullUrl["urn:uuid:".Length..], "D");
        uuid.Version.ShouldBe(8);
        (uuid.Variant & 0b1100).ShouldBe(0b1000);
    }

    [Fact]
    public void GivenAnotherRevisionOrSystemOfTheSameObject_WhenAnIdIsAssigned_ThenTheIdAndFullUrlAreTheSame()
    {
        ResourceIdentity? first = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::ignixa-openehr::1", Mapping, "/content[1]#1"));

        ResourceIdentity? later = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::other.example::7", Mapping, "/content[1]#1"));

        later.ShouldNotBeNull().ShouldBe(first);
    }

    [Fact]
    public void GivenAnotherVersionedObject_WhenAnIdIsAssigned_ThenTheIdAndFullUrlDiffer()
    {
        ResourceIdentity first = DeterministicFhirResourceIds.For(new ResourceIdRequest(ObjectUid + "::s::1", Mapping, "/content[1]#1"))!;

        ResourceIdentity other = DeterministicFhirResourceIds.For(new ResourceIdRequest(OtherObjectUid + "::s::1", Mapping, "/content[1]#1"))!;

        other.LogicalId.ShouldNotBe(first.LogicalId);
        other.FullUrl.ShouldNotBe(first.FullUrl);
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

    [GeneratedRegex(@"\Aurn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z")]
    private static partial Regex UrnUuid();
}
