// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

public sealed class FhirSourceDeletionAuditTests
{
    private const string Base = "https://fhir.example.org/r4";

    private static readonly SourceResourceKey Bp = new(Base, "Observation", "bp");
    private static readonly DateTimeOffset LastModified = new DateTimeOffset(2026, 12, 15, 4, 4, 0, 123, TimeSpan.FromHours(13)).AddTicks(4567);

    [Fact]
    public void GivenADeletionsSourceVersion_WhenDescribedAndReadBack_ThenTheVersionAndTheInstantRoundTripToTheTick()
    {
        DvText description = FhirSourceDeletionAudit.Description(Bp, new FhirSourceVersion("3", LastModified));

        description.Value.ShouldBe("FHIR source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00.1234567+13:00");
        FhirSourceVersion read = FhirSourceDeletionAudit.SourceVersionOf(With(description.Value), Bp).ShouldNotBeNull();
        read.VersionId.ShouldBe("3");
        read.LastUpdated.ShouldNotBeNull().UtcTicks.ShouldBe(LastModified.UtcTicks);
    }

    [Theory]
    [InlineData("FHIR source deletion Observation/other/_history/3 lastUpdated 2026-12-15T04:04:00.0000000+00:00")]
    [InlineData("FHIR source deletion Condition/bp/_history/3 lastUpdated 2026-12-15T04:04:00.0000000+00:00")]
    [InlineData("FHIR source deletion Observation/bp/_history/3 2 lastUpdated 2026-12-15T04:04:00.0000000+00:00")]
    [InlineData("FHIR source deletion Observation/bp/_history/ lastUpdated 2026-12-15T04:04:00.0000000+00:00")]
    [InlineData("FHIR source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00Z")]
    [InlineData("FHIR source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00.0000000+0000")]
    [InlineData("FHIR source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00.0000000-00:00")]
    [InlineData("FHIR source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00.0000000+13")]
    [InlineData("FHIR source deletion Observation/bp/_history/3 lastUpdated  2026-12-15T04:04:00.0000000+00:00")]
    [InlineData("FHIR source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00.0000000+00:00 ")]
    [InlineData("FHIR source deletion Observation/bp/_history/3")]
    [InlineData("fhir source deletion Observation/bp/_history/3 lastUpdated 2026-12-15T04:04:00.0000000+00:00")]
    [InlineData("Deleted by a clinician.")]
    public void GivenADescriptionThatIsNotTheFormForTheResource_WhenRead_ThenThereIsNone(string description)
    {
        FhirSourceDeletionAudit.SourceVersionOf(With(description), Bp).ShouldBeNull();
    }

    [Fact]
    public void GivenAnAuditWithoutADescription_WhenRead_ThenThereIsNone()
    {
        FhirSourceDeletionAudit.SourceVersionOf(new AuditDetails(), Bp).ShouldBeNull();
    }

    private static AuditDetails With(string? description) => new() { Description = new DvText { Value = description } };
}
