// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The local party adapter (design section 2, D4): a mapping to <c>/composer</c> or <c>/context/health_care_facility</c>
/// from a FHIR Reference resolved within the source to a Practitioner, PractitionerRole or Organization writes a
/// PARTY_IDENTIFIED whose <c>external_ref</c> is a PARTY_REF to that reference (namespace and scheme <c>N/A</c>, type
/// <c>PARTY</c>, as openFHIR writes it). Nothing is looked up and no name is invented. Anything else is reported,
/// positioned and value-free, and the caller's value stays.
/// </summary>
public class ToOpenEhrPartyTests
{
    private const string PartyMappings = """

        - name: "composer"
          with: { fhir: "$resource.performer", openehr: "$composition/composer" }
        - name: "facility"
          with: { fhir: "$resource.performer", openehr: "$composition/context/health_care_facility" }
        """;

    // The normalized {type}/{id} of the resolved entry, not the reference as spelled (D5).
    private const string LabId = "Organization/lab";

    private const string Organization = """
        ,{"fullUrl":"http://example.org/fhir/Organization/lab","resource":{"resourceType":"Organization","id":"lab","name":"SECRET-lab"}}
        """;

    private static string Bundle(string performers, string parties = Organization, string observationExtra = "") =>
        $$$"""
        {"resourceType":"Bundle","type":"collection","entry":[
          {"fullUrl":"http://example.org/fhir/Observation/o1","resource":{{{ToOpenEhrWalkTests.Pressure("o1", 120, 80, extra: $",\"performer\":[{performers}]{observationExtra}")}}}}{{{parties}}}]}
        """;

    private static FhirConnectResult<Composition> Run(string json, ConstructionContext? context = null) =>
        InboundHarness.Run(ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings + PartyMappings), InboundTemplate.Template, json, context);

    // A facility reached through a selector hop: the performer's PractitionerRole, then its organization Reference.
    private const string HopSelector = "$resource.performer.resolve().ofType(PractitionerRole).organization";

    private static FhirConnectResult<Composition> RunHop(string json) =>
        InboundHarness.Run(
            ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings + $"\n- name: \"facility\"\n  with: {{ fhir: \"{HopSelector}\", openehr: \"$composition/context/health_care_facility\" }}\n  unidirectional: \"fhir->openehr\""),
            InboundTemplate.Template,
            json);

    private const string Role = """
        ,{"fullUrl":"http://example.org/fhir/PractitionerRole/role","resource":{"resourceType":"PractitionerRole","id":"role","organization":{"reference":"Organization/lab"}}}
        """;

    [Fact]
    public void GivenAFacilitySelectorWhoseHopDoesNotResolve_WhenConverted_ThenTheFallbackIsReportedAtTheSelector()
    {
        var result = RunHop(Bundle("""{"reference":"PractitionerRole/SECRET-missing"}"""));

        InboundHarness.Value(result).Context!.HealthCareFacility.ShouldBeNull();
        PartyIssues(result).ShouldContain(issue => issue.Code == FhirConnectIssueCodes.UnresolvedReference, InboundHarness.Describe(result));
        var fallback = PartyIssues(result).Where(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped).ShouldHaveSingleItem(InboundHarness.Describe(result));
        fallback.OpenEhrPath.ShouldBe("/context/health_care_facility");
        fallback.FhirPath.ShouldBe(HopSelector);
        fallback.Message.ShouldBe("no mapped party could be converted for the health care facility, and the caller gives none, so the composition has no facility");
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAFacilitySelectorWhoseHopResolves_WhenConverted_ThenTheOrganizationIsTheFacilityWithoutAFallback()
    {
        var result = RunHop(Bundle("""{"reference":"PractitionerRole/role"}""", Role + Organization));

        ShouldReferTo(InboundHarness.Value(result).Context!.HealthCareFacility, LabId);
        PartyIssues(result).ShouldBeEmpty(InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAnUnresolvedHopAndALaterOneThatResolves_WhenConverted_ThenTheMappedFacilitySuppressesTheFallback()
    {
        var result = RunHop(Bundle("""{"reference":"PractitionerRole/missing"},{"reference":"PractitionerRole/role"}""", Role + Organization));

        ShouldReferTo(InboundHarness.Value(result).Context!.HealthCareFacility, LabId);
        PartyIssues(result).Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.UnresolvedReference], InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAFacilitySelectorWhoseCompleteReadIsEmpty_WhenConverted_ThenNoFallbackIsReported()
    {
        const string roleWithoutOrganization = """,{"fullUrl":"http://example.org/fhir/PractitionerRole/role","resource":{"resourceType":"PractitionerRole","id":"role"}}""";

        var result = RunHop(Bundle("""{"reference":"PractitionerRole/role"}""", roleWithoutOrganization));

        InboundHarness.Value(result).Context!.HealthCareFacility.ShouldBeNull();
        PartyIssues(result).ShouldBeEmpty(InboundHarness.Describe(result));
    }

    [Theory]
    [InlineData("STRING")]
    [InlineData("IDENTIFIER")]
    public void GivenAPartyMappingWithAnExplicitTypeThatDoesNotAcceptAReference_WhenConverted_ThenItIsAmbiguousAndNoPartyIsMapped(string type)
    {
        var typed = $"\n- name: \"composer\"\n  with: {{ fhir: \"$resource.performer\", openehr: \"$composition/composer\" }}\n  type: \"{type}\"";

        var result = InboundHarness.Run(ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings + typed), InboundTemplate.Template, Bundle("""{"reference":"Organization/lab"}"""));

        InboundHarness.Value(result).Composer.ShouldBeOfType<PartySelf>();
        var refused = PartyIssues(result).Where(issue => issue.Code == FhirConnectIssueCodes.AmbiguousType).ShouldHaveSingleItem(InboundHarness.Describe(result));
        refused.FhirPath.ShouldBe("Bundle.entry[0].resource.performer[0]");
        refused.OpenEhrPath.ShouldBe("/composer");
        // F130: the typed mapping is configuration; the performer it could not carry is source data (the fallback).
        PartyIssues(result).Select(issue => (issue.Code, issue.Category)).ShouldBe(
            [(FhirConnectIssueCodes.AmbiguousType, FhirConnectIssueCategory.Configuration), (FhirConnectIssueCodes.MappingSkipped, FhirConnectIssueCategory.SourceData)],
            ignoreOrder: true,
            InboundHarness.Describe(result));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    private static FhirConnectIssue[] PartyIssues(FhirConnectResult<Composition> result) =>
        [.. result.Issues.Where(issue => issue.MappingName is "composer" or "facility")];

    private static void ShouldReferTo(PartyProxy? party, string reference)
    {
        var identified = party.ShouldBeOfType<PartyIdentified>();
        identified.Name.ShouldBeNull();
        (identified.Identifiers ?? []).ShouldBeEmpty();
        var external = identified.ExternalRef.ShouldNotBeNull();
        external.Namespace.ShouldBe("N/A");
        external.Type.ShouldBe("PARTY");
        var id = external.Id.ShouldBeOfType<GenericId>();
        id.Value.ShouldBe(reference);
        id.Scheme.ShouldBe("N/A");
    }

    [Theory]
    [InlineData("Organization", "lab")]
    [InlineData("Practitioner", "doc")]
    [InlineData("PractitionerRole", "role")]
    public void GivenAPerformerResolvedToALocalParty_WhenConverted_ThenComposerAndFacilityReferToIt(string type, string id)
    {
        var party = $$$""",{"fullUrl":"http://example.org/fhir/{{{type}}}/{{{id}}}","resource":{"resourceType":"{{{type}}}","id":"{{{id}}}"}}""";

        var result = Run(Bundle($$$"""{"reference":"{{{type}}}/{{{id}}}"}""", party));

        var composition = InboundHarness.Value(result);
        ShouldReferTo(composition.Composer, $"{type}/{id}");
        ShouldReferTo(composition.Context!.HealthCareFacility, $"{type}/{id}");
        PartyIssues(result).ShouldBeEmpty(InboundHarness.Describe(result));
        ToOpenEhrWalkTests.Magnitudes(composition, InboundTemplate.Systolic).ShouldBe([120]);
    }

    [Fact]
    public void GivenALocalOrganization_WhenConverted_ThenNothingOfItsContentIsCopiedIntoTheParty()
    {
        var result = Run(Bundle("""{"reference":"Organization/lab","display":"SECRET-display"}"""));

        ShouldReferTo(InboundHarness.Value(result).Composer, LabId);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAPerformerThatDoesNotResolve_WhenConverted_ThenItIsReportedAndTheCallersComposerStaysWithoutAFacility()
    {
        var result = Run(Bundle("""{"reference":"Organization/SECRET-missing"}"""));

        var composition = InboundHarness.Value(result);
        composition.Composer.ShouldBeOfType<PartySelf>();
        composition.Context!.HealthCareFacility.ShouldBeNull();
        var issues = PartyIssues(result);
        issues.Where(issue => issue.Code == FhirConnectIssueCodes.UnresolvedReference).Count().ShouldBe(2, InboundHarness.Describe(result));

        // The fallback is reported too, once per field, at the first attempt: the composer keeps the caller's value, and
        // the facility, which the caller does not give, is absent.
        issues.Where(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped).Select(issue => (issue.MappingName, issue.OpenEhrPath, issue.Message)).ShouldBe(
        [
            ("composer", "/composer", "no mapped party could be converted for the composer, so the caller's construction-context composer is kept"),
            ("facility", "/context/health_care_facility", "no mapped party could be converted for the health care facility, and the caller gives none, so the composition has no facility"),
        ], ignoreOrder: true);
        issues.Length.ShouldBe(4, InboundHarness.Describe(result));
        issues.ShouldAllBe(issue => issue.FhirPath == "Bundle.entry[0].resource.performer[0]" && issue.Severity == FhirConnectIssueSeverity.Warning);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenADisplayOnlyPerformer_WhenConverted_ThenNoPartyIsInventedFromItsDisplay()
    {
        var result = Run(Bundle("""{"display":"SECRET-name"}"""));

        InboundHarness.Value(result).Composer.ShouldBeOfType<PartySelf>();
        PartyIssues(result).Select(issue => issue.Code).Distinct().ShouldBe([FhirConnectIssueCodes.UnresolvedReference, FhirConnectIssueCodes.MappingSkipped], ignoreOrder: true);
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAPerformerResolvedToAResourceThatIsNotAParty_WhenConverted_ThenItIsReportedAndNothingIsMapped()
    {
        const string patient = """,{"fullUrl":"http://example.org/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p"}}""";

        var result = Run(Bundle("""{"reference":"Patient/p"}""", patient));

        var composition = InboundHarness.Value(result);
        composition.Composer.ShouldBeOfType<PartySelf>();
        composition.Context!.HealthCareFacility.ShouldBeNull();
        PartyIssues(result).Select(issue => (issue.Code, issue.Category)).ShouldBe(
            [
                (FhirConnectIssueCodes.UnsupportedConstruct, FhirConnectIssueCategory.SourceData),
                (FhirConnectIssueCodes.UnsupportedConstruct, FhirConnectIssueCategory.SourceData),
                (FhirConnectIssueCodes.MappingSkipped, FhirConnectIssueCategory.SourceData),
                (FhirConnectIssueCodes.MappingSkipped, FhirConnectIssueCategory.SourceData),
            ],
            ignoreOrder: true,
            InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAContainedPerformer_WhenConverted_ThenItHasNoIdentityOutsideTheSourceAndIsNotMapped()
    {
        var result = Run(Bundle("""{"reference":"#org"}""", string.Empty, observationExtra: ""","contained":[{"resourceType":"Organization","id":"org"}]"""));

        InboundHarness.Value(result).Composer.ShouldBeOfType<PartySelf>();
        PartyIssues(result).Select(issue => (issue.Code, issue.Category)).ShouldBe(
            [
                (FhirConnectIssueCodes.UnsupportedConstruct, FhirConnectIssueCategory.SourceData),
                (FhirConnectIssueCodes.UnsupportedConstruct, FhirConnectIssueCategory.SourceData),
                (FhirConnectIssueCodes.MappingSkipped, FhirConnectIssueCategory.SourceData),
                (FhirConnectIssueCodes.MappingSkipped, FhirConnectIssueCategory.SourceData),
            ],
            ignoreOrder: true,
            InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAnUnresolvedPerformerFollowedByOneThatResolves_WhenConverted_ThenTheMappedPartyIsUsedAndNoFallbackIsReported()
    {
        var result = Run(Bundle("""{"reference":"Organization/missing"},{"reference":"Organization/lab"}"""));

        ShouldReferTo(InboundHarness.Value(result).Composer, LabId);
        PartyIssues(result).Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.UnresolvedReference, FhirConnectIssueCodes.UnresolvedReference], InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenTwoPerformersNamingDifferentParties_WhenConverted_ThenTheFirstIsKeptAndTheSecondIsAConflict()
    {
        const string second = """,{"fullUrl":"http://example.org/fhir/Organization/other","resource":{"resourceType":"Organization","id":"other"}}""";

        var result = Run(Bundle("""{"reference":"Organization/lab"},{"reference":"Organization/other"}""", Organization + second));

        var composition = InboundHarness.Value(result);
        ShouldReferTo(composition.Composer, LabId);
        ShouldReferTo(composition.Context!.HealthCareFacility, LabId);
        PartyIssues(result).Select(issue => (issue.Code, issue.OpenEhrPath)).ShouldBe(
            [(FhirConnectIssueCodes.OpenEhrConflict, "/composer"), (FhirConnectIssueCodes.OpenEhrConflict, "/context/health_care_facility")], ignoreOrder: true);
    }

    [Fact]
    public void GivenTwoPerformersSpellingTheSamePartyDifferently_WhenConverted_ThenTheyAgreeWithoutAConflict()
    {
        // Two spellings of one entry resolve to that entry, so they are one party and merge.
        var result = Run(Bundle("""{"reference":"Organization/lab"},{"reference":"http://example.org/fhir/Organization/lab"}"""));

        ShouldReferTo(InboundHarness.Value(result).Composer, LabId);
        PartyIssues(result).ShouldBeEmpty(InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenTwoEntriesAtDifferentRestBasesWithOneTypeAndId_WhenBothArePerformers_ThenTheyAreDistinctPartiesAndTheSecondIsAConflict()
    {
        // Both are named unambiguously by their absolute references. They share the normalized id Organization/lab, but the
        // resolver found two entries, so they are two parties: the second conflicts instead of merging into the first.
        const string parties = """
            ,{"fullUrl":"http://a.example/fhir/Organization/lab","resource":{"resourceType":"Organization","id":"lab"}}
            ,{"fullUrl":"http://b.example/fhir/Organization/lab","resource":{"resourceType":"Organization","id":"lab"}}
            """;

        var result = Run(Bundle("""{"reference":"http://a.example/fhir/Organization/lab"},{"reference":"http://b.example/fhir/Organization/lab"}""", parties));

        var composition = InboundHarness.Value(result);
        ShouldReferTo(composition.Composer, LabId);
        ShouldReferTo(composition.Context!.HealthCareFacility, LabId);
        PartyIssues(result).Select(issue => (issue.Code, issue.OpenEhrPath)).ShouldBe(
            [(FhirConnectIssueCodes.OpenEhrConflict, "/composer"), (FhirConnectIssueCodes.OpenEhrConflict, "/context/health_care_facility")], ignoreOrder: true);
    }

    [Fact]
    public void GivenConflictingPartiesWithSentinelIdentities_WhenConverted_ThenNoIssueDisclosesAnIdOrFullUrl()
    {
        const string parties = """
            ,{"fullUrl":"http://a.example/SECRETbaseA/Organization/SECRETidA","resource":{"resourceType":"Organization","id":"SECRETidA"}}
            ,{"fullUrl":"http://b.example/SECRETbaseB/Organization/SECRETidA","resource":{"resourceType":"Organization","id":"SECRETidA"}}
            """;

        var result = Run(Bundle(
            """{"reference":"http://a.example/SECRETbaseA/Organization/SECRETidA"},{"reference":"http://b.example/SECRETbaseB/Organization/SECRETidA"}""", parties));

        PartyIssues(result).Where(issue => issue.Code == FhirConnectIssueCodes.OpenEhrConflict).Count().ShouldBe(2, InboundHarness.Describe(result));
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    [Fact]
    public void GivenAPerformerEntryWithoutAFullUrl_WhenItResolvesByItsTypeAndId_ThenThePartyIsNamedByThem()
    {
        const string withoutFullUrl = """,{"resource":{"resourceType":"Organization","id":"lab"}}""";

        var result = Run(Bundle("""{"reference":"Organization/lab"}""", withoutFullUrl));

        ShouldReferTo(InboundHarness.Value(result).Composer, "Organization/lab");
        PartyIssues(result).ShouldBeEmpty(InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAPerformerEntryWithoutAnId_WhenConverted_ThenThePartyIsNamedByItsFullUrl()
    {
        const string anonymous = """,{"fullUrl":"urn:uuid:7f2d8a64-1c4b-4f0e-9a51-3b6c2d9e8f10","resource":{"resourceType":"Organization"}}""";

        var result = Run(Bundle("""{"reference":"urn:uuid:7f2d8a64-1c4b-4f0e-9a51-3b6c2d9e8f10"}""", anonymous));

        ShouldReferTo(InboundHarness.Value(result).Composer, "urn:uuid:7f2d8a64-1c4b-4f0e-9a51-3b6c2d9e8f10");
        PartyIssues(result).ShouldBeEmpty(InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenACallerFacility_WhenAPerformerResolves_ThenTheMappedFacilityWins()
    {
        var caller = new PartyIdentified { Name = "Caller clinic" };

        var result = Run(Bundle("""{"reference":"Organization/lab"}"""), InboundHarness.Context(InboundTemplate.TemplateId) with { HealthCareFacility = caller });

        ShouldReferTo(InboundHarness.Value(result).Context!.HealthCareFacility, LabId);
    }

    [Fact]
    public void GivenACallerFacility_WhenThePerformerDoesNotResolve_ThenTheCallersFacilityStaysAndTheFallbackIsReported()
    {
        var caller = new PartyIdentified { Name = "Caller clinic" };

        var result = Run(Bundle("""{"reference":"Organization/missing"}"""), InboundHarness.Context(InboundTemplate.TemplateId) with { HealthCareFacility = caller });

        InboundHarness.Value(result).Context!.HealthCareFacility.ShouldBeOfType<PartyIdentified>().Name.ShouldBe("Caller clinic");
        var fallback = PartyIssues(result).Where(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped && issue.OpenEhrPath == "/context/health_care_facility")
            .ShouldHaveSingleItem(InboundHarness.Describe(result));
        fallback.Message.ShouldBe("no mapped party could be converted for the health care facility, so the caller's construction-context facility is kept");
        fallback.FhirPath.ShouldBe("Bundle.entry[0].resource.performer[0]");
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    [Fact]
    public void GivenAProtectedPerformerThatIsNotAParty_WhenConverted_ThenItIsWithheldBeforeItsTypeIsJudged()
    {
        // The label is checked right after resolution: no diagnostic says the protected target is not a party type.
        const string labelled = """
            ,{"fullUrl":"http://example.org/fhir/Patient/p","resource":{"resourceType":"Patient","id":"p",
              "meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}]}}}
            """;

        var result = Run(Bundle("""{"reference":"Patient/p"}""", labelled));

        var composition = InboundHarness.Value(result);
        composition.Composer.ShouldBeOfType<PartySelf>();
        composition.Context!.HealthCareFacility.ShouldBeNull();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld && issue.FhirPath == "Bundle.entry[1].resource", InboundHarness.Describe(result));
        PartyIssues(result).ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.UnsupportedConstruct, InboundHarness.Describe(result));
        PartyIssues(result).ShouldAllBe(issue => !issue.Message.Contains("Practitioner", StringComparison.Ordinal));
    }

    [Fact]
    public void GivenSoManyUnresolvedPerformersThatTheIssueListOverflows_WhenConverted_ThenBothFallbackNoticesAreStillListed()
    {
        // 130 performers, each unresolved for both the composer and the facility: 260 ordinary issues fill the list first.
        var performers = string.Join(",", Enumerable.Range(0, 130).Select(i => $$"""{"reference":"Organization/missing{{i}}"}"""));

        var result = Run(Bundle(performers));

        InboundHarness.Value(result).Composer.ShouldBeOfType<PartySelf>();
        result.Issues.Count.ShouldBeLessThanOrEqualTo(FhirConnect.Reading.SourceLimits.MaxIssues);
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.InputLimit && issue.MappingName == null);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.MappingSkipped).Select(issue => issue.OpenEhrPath)
            .ShouldBe(["/composer", "/context/health_care_facility"], ignoreOrder: true, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAPerformerPartyWithAnUncarriedSecurityLabel_WhenConverted_ThenThePartyIsWithheldAndTheCallersComposerStays()
    {
        const string labelled = """
            ,{"fullUrl":"http://example.org/fhir/Organization/lab","resource":{"resourceType":"Organization","id":"lab",
              "meta":{"security":[{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}]}}}
            """;

        var result = Run(Bundle("""{"reference":"Organization/lab"}""", labelled));

        var composition = InboundHarness.Value(result);
        composition.Composer.ShouldBeOfType<PartySelf>();
        composition.Context!.HealthCareFacility.ShouldBeNull();
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld && issue.FhirPath == "Bundle.entry[1].resource", InboundHarness.Describe(result));
    }
}
