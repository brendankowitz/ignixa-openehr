// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class SubjectLinkIdentityTests
{
    private static readonly SubjectKey Key = new("patients", "p-1");

    [Theory]
    [InlineData("", "PERSON")]
    [InlineData("fhir", "")]
    public void GivenAnEmptySchemeOrPartyType_WhenConstructed_ThenThrows(string scheme, string partyType)
    {
        Should.Throw<ArgumentException>(() => new SubjectLinkIdentity(Key, scheme, partyType));
    }

    [Fact]
    public void GivenANullPart_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentNullException>(() => new SubjectLinkIdentity(null!, "fhir", "PERSON"));
        Should.Throw<ArgumentNullException>(() => new SubjectLinkIdentity(Key, null!, "PERSON"));
        Should.Throw<ArgumentNullException>(() => new SubjectLinkIdentity(Key, "fhir", null!));
    }

    [Fact]
    public void GivenSameParts_WhenCompared_ThenEqual()
    {
        new SubjectLinkIdentity(new SubjectKey("patients", "p-1"), "fhir", "PERSON").ShouldBe(new SubjectLinkIdentity(Key, "fhir", "PERSON"));
    }

    [Theory]
    [InlineData("mrn", "PERSON")]
    [InlineData("FHIR", "PERSON")]
    [InlineData("fhir ", "PERSON")]
    [InlineData("fhir", "person")]
    [InlineData("fhir", "PERSON ")]
    public void GivenTheSameKeyWithAnotherSchemeOrPartyType_WhenCompared_ThenNotEqualBecauseComparisonIsOrdinal(string scheme, string partyType)
    {
        new SubjectLinkIdentity(Key, scheme, partyType).ShouldNotBe(new SubjectLinkIdentity(Key, "fhir", "PERSON"));
    }

    [Fact]
    public void GivenEhrStatusWithAGenericIdAndType_WhenItsLinkIsRead_ThenItIsTheKeySchemeAndType()
    {
        SubjectLinkIdentity.TryFromEhrStatus(Status(new GenericId { Value = "p-1", Scheme = "fhir" }, "PERSON"), out SubjectLinkIdentity? link)
            .ShouldBeTrue();

        link.ShouldBe(new SubjectLinkIdentity(Key, "fhir", "PERSON"));
    }

    [Fact]
    public void GivenEhrStatusWithoutAnExternalRef_WhenItsLinkIsRead_ThenThereIsNoLink()
    {
        SubjectLinkIdentity.TryFromEhrStatus(new EhrStatus { Subject = new PartySelf() }, out SubjectLinkIdentity? link).ShouldBeTrue();

        link.ShouldBeNull();
    }

    [Theory]
    [InlineData(null, "PERSON")]
    [InlineData("", "PERSON")]
    [InlineData("fhir", null)]
    [InlineData("fhir", "")]
    public void GivenEhrStatusWhoseKeyIsValidButSchemeOrTypeIsMissing_WhenItsLinkIsRead_ThenThereIsNoLinkToMatch(string? scheme, string? type)
    {
        SubjectLinkIdentity.TryFromEhrStatus(Status(new GenericId { Value = "p-1", Scheme = scheme }, type), out SubjectLinkIdentity? link)
            .ShouldBeTrue();

        link.ShouldBeNull();
    }

    [Fact]
    public void GivenEhrStatusWhoseIdIsNotAGenericId_WhenItsLinkIsRead_ThenThereIsNoLinkToMatch()
    {
        SubjectLinkIdentity.TryFromEhrStatus(Status(new HierObjectId { Value = "p-1" }, "PERSON"), out SubjectLinkIdentity? link)
            .ShouldBeTrue();

        link.ShouldBeNull();
    }

    [Fact]
    public void GivenEhrStatusWithAHalfSpecifiedExternalRef_WhenItsLinkIsRead_ThenItIsRejectedAsTheKeyIs()
    {
        SubjectLinkIdentity.TryFromEhrStatus(Status(new GenericId { Value = string.Empty, Scheme = "fhir" }, "PERSON"), out SubjectLinkIdentity? link)
            .ShouldBeFalse();

        link.ShouldBeNull();
    }

    [Fact]
    public void GivenAFhirPatientLink_WhenItsSourceIsRead_ThenItIsThePatientResourceOfTheNamespaceEndpoint()
    {
        var link = new SubjectLinkIdentity(
            new SubjectKey("https://fhir.example/r4", "p-1"), SubjectLinkIdentity.FhirPatientScheme, SubjectLinkIdentity.FhirPatientPartyType);

        link.FhirPatientSource.ShouldBe(new Ingestion.SourceResourceKey("https://fhir.example/r4", "Patient", "p-1"));
        SubjectLinkIdentity.FhirPatientScheme.ShouldBe("fhir");
        SubjectLinkIdentity.FhirPatientPartyType.ShouldBe("PERSON");
    }

    [Theory]
    [InlineData("mrn", "PERSON")]
    [InlineData("FHIR", "PERSON")]
    [InlineData("fhir", "ORGANISATION")]
    public void GivenALinkThatIsNotAFhirPatientLink_WhenItsSourceIsRead_ThenItHasNone(string scheme, string partyType)
    {
        new SubjectLinkIdentity(Key, scheme, partyType).FhirPatientSource.ShouldBeNull();
    }

    private static EhrStatus Status(ObjectId id, string? type) =>
        new()
        {
            Subject = new PartySelf
            {
                ExternalRef = new PartyRef { Namespace = "patients", Type = type, Id = id },
            },
        };
}
