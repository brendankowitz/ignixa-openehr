// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

public sealed class FhirSourceFeederAuditTests
{
    private const string Base = "https://fhir.example.org/r4";

    private static readonly SourceResourceKey Bp = new(Base, "Observation", "bp");
    private static readonly DateTimeOffset LastUpdated = new DateTimeOffset(2026, 12, 15, 4, 2, 0, 123, TimeSpan.FromHours(13)).AddTicks(4567);

    [Fact]
    public void GivenAnAuditWithTheEntrysInstant_WhenItsSourceVersionIsRead_ThenTheVersionAndTheInstantRoundTripToTheTick()
    {
        Composition composition = With(FhirSourceFeederAudit.Create(Base, "Observation", "bp", "7", "p1", LastUpdated));

        FhirSourceVersion version = FhirSourceFeederAudit.SourceVersionOf(composition, Bp).ShouldNotBeNull();

        version.VersionId.ShouldBe("7");
        version.LastUpdated.ShouldNotBeNull().UtcTicks.ShouldBe(LastUpdated.UtcTicks);
    }

    [Fact]
    public void GivenADollarCommitAudit_WhenItsSourceVersionIsRead_ThenItHasNoInstantAndTheAuditHasNoTime()
    {
        FeederAudit audit = FhirSourceFeederAudit.Create(Base, "Observation", "bp", "7", "p1");

        audit.OriginatingSystemAudit!.Time.ShouldBeNull();
        FhirSourceFeederAudit.SourceVersionOf(With(audit), Bp).ShouldBe(new FhirSourceVersion("7", null));
    }

    [Theory]
    [InlineData("Observation", "other", "7")]
    [InlineData("Condition", "bp", "7")]
    [InlineData("Observation", "bp", null)]
    public void GivenAnAuditOfAnotherResourceOrWithoutAVersion_WhenItsSourceVersionIsRead_ThenThereIsNone(string type, string id, string? versionId)
    {
        Composition composition = With(FhirSourceFeederAudit.Create(Base, type, id, versionId, "p1"));

        FhirSourceFeederAudit.SourceVersionOf(composition, Bp).ShouldBeNull();
    }

    [Fact]
    public void GivenAnAuditOfAnotherSource_WhenItsSourceVersionIsRead_ThenThereIsNone()
    {
        Composition composition = With(FhirSourceFeederAudit.Create("https://elsewhere.example.org/r4", "Observation", "bp", "7", "p1"));

        FhirSourceFeederAudit.SourceVersionOf(composition, Bp).ShouldBeNull();
    }

    [Theory]
    [InlineData("2026-12-15T04:02:00Z")]
    [InlineData("not a time")]
    public void GivenAnAuditTimeNotInTheFormatTheJobWrites_WhenItsSourceVersionIsRead_ThenThereIsNone(string time)
    {
        FeederAudit audit = FhirSourceFeederAudit.Create(Base, "Observation", "bp", "7", "p1", LastUpdated);
        audit.OriginatingSystemAudit!.Time = new DvDateTime { Value = time };

        FhirSourceFeederAudit.SourceVersionOf(With(audit), Bp).ShouldBeNull();
    }

    [Fact]
    public void GivenACompositionWithoutAnAudit_WhenItsSourceVersionIsRead_ThenThereIsNone()
    {
        FhirSourceFeederAudit.SourceVersionOf(new Composition(), Bp).ShouldBeNull();
    }

    [Theory]
    [InlineData("1 2")]
    [InlineData("7*")]
    [InlineData("a_b")]
    [InlineData("v\u00e9")]
    [InlineData("7/8")]
    [InlineData("")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345")]
    public void GivenAnAuditWithAValidTimeAndAVersionIdThatIsNotAFhirId_WhenItsSourceVersionIsRead_ThenThereIsNone(string versionId)
    {
        // The time alone would order the version; a version id the walker could never have read is not readable either.
        FeederAudit audit = FhirSourceFeederAudit.Create(Base, "Observation", "bp", "7", "p1", LastUpdated);
        audit.OriginatingSystemItemIds![0].Id = $"Observation/bp/_history/{versionId}";

        FhirSourceFeederAudit.SourceVersionOf(With(audit), Bp).ShouldBeNull();
    }

    [Fact]
    public void GivenAnAuditWithAVersionIdOfSixtyFourIdCharacters_WhenItsSourceVersionIsRead_ThenItIsRead()
    {
        string versionId = new string('a', 60) + "-.Z9";
        FeederAudit audit = FhirSourceFeederAudit.Create(Base, "Observation", "bp", versionId, "p1", LastUpdated);

        FhirSourceFeederAudit.SourceVersionOf(With(audit), Bp).ShouldNotBeNull().VersionId.ShouldBe(versionId);
    }

    private static Composition With(FeederAudit audit) => new() { FeederAudit = audit };
}
