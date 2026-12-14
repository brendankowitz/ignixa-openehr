// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The security-label allow-list of <see cref="ToOpenEhrSettings.CarriedSecurityLabels"/> (DECISION p11-labels): empty by
/// default so the engine fails closed, exact on system and code, and every label of a resource must be carried.
/// </summary>
public class ToOpenEhrSecurityLabelTests
{
    private const string HtestJson = """{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST"}""";
    private const string ConfidentialityRJson = """{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}""";
    private const string Marker = "ActReason";

    private static readonly SecurityLabel[] Htest = [EngineFixtures.HtestLabel];

    private static string Labelled(string observation, params string[] labels) =>
        observation.Replace("\"status\":\"final\"", "\"meta\":{\"security\":[" + string.Join(",", labels) + "]},\"status\":\"final\"", StringComparison.Ordinal);

    private static string WithContainedDevice(string labels) =>
        Pressure().Replace("\"status\":\"final\"", "\"contained\":[{\"resourceType\":\"Device\",\"id\":\"dev\",\"meta\":{\"security\":[" + labels + "]}}],\"device\":{\"reference\":\"#dev\"},\"status\":\"final\"", StringComparison.Ordinal);
    private static string Pressure() => ToOpenEhrWalkTests.Pressure("o1", 120, 80);

    private static ToOpenEhrSettings Settings(params SecurityLabel[] carried) => new() { CarriedSecurityLabels = new HashSet<SecurityLabel>(carried) };

    private static FhirConnectResult<Composition> Run(string json, ToOpenEhrSettings settings) =>
        new FhirConnectEngine(ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings), null, [InboundTemplate.Template], settings)
            .ToOpenEhr(InboundHarness.Node(json), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));

    private static void ShouldBeWithheld(FhirConnectResult<Composition> result, string path = "Observation")
    {
        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty();
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem(InboundHarness.Describe(result)).FhirPath.ShouldBe(path);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, Marker);
        InboundHarness.ShouldNotDisclose(result, "HTEST");
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
    }

    private static void ShouldBeConverted(FhirConnectResult<Composition> result)
    {
        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenTheDefaultSettings_WhenALabelledObservationIsConverted_ThenItIsWithheldAndNothingIsDisclosed()
    {
        ToOpenEhrSettings.Default.CarriedSecurityLabels.ShouldBeEmpty();

        ShouldBeWithheld(Run(Labelled(Pressure(), HtestJson), ToOpenEhrSettings.Default));
    }

    [Fact]
    public void GivenAnAllowedLabel_WhenALabelledObservationIsConverted_ThenItsValueIsMapped()
    {
        ShouldBeConverted(Run(Labelled(Pressure(), HtestJson), Settings(Htest)));
    }

    [Fact]
    public void GivenAnAllowedLabelWithDisplayVersionAndSelection_WhenConverted_ThenOnlySystemAndCodeAreMatched()
    {
        var label = """{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","version":"other","code":"HTEST","display":"anything","userSelected":true}""";

        ShouldBeConverted(Run(Labelled(Pressure(), label), Settings(Htest)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenAnAllowedLabelBesideAnotherInTheSameMeta_WhenConverted_ThenTheResourceIsWithheld(bool allowedFirst)
    {
        var labels = allowedFirst ? new[] { HtestJson, ConfidentialityRJson } : [ConfidentialityRJson, HtestJson];

        ShouldBeWithheld(Run(Labelled(Pressure(), labels), Settings(Htest)));
    }

    [Fact]
    public void GivenTwoAllowedLabels_WhenAResourceCarriesBoth_ThenItIsConverted()
    {
        var both = Settings(EngineFixtures.HtestLabel, new SecurityLabel("http://terminology.hl7.org/CodeSystem/v3-Confidentiality", "R"));

        ShouldBeConverted(Run(Labelled(Pressure(), HtestJson, ConfidentialityRJson), both));
    }

    [Theory]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"TREAT"}""")] // same system, other code
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"htest"}""")] // code case
    [InlineData("""{"system":"HTTP://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST"}""")] // system case
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason/","code":"HTEST"}""")] // trailing slash
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"HTEST"}""")] // same code, other system
    [InlineData("""{"code":"HTEST"}""")] // no system
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason"}""")] // no code
    public void GivenALabelThatIsNotExactlyAllowed_WhenConverted_ThenTheResourceIsWithheld(string label)
    {
        ShouldBeWithheld(Run(Labelled(Pressure(), label), Settings(Htest)));
    }

    [Theory]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST","_code":{"extension":[{"url":"urn:sample","valueString":"x"}]}}""")]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","_system":{"extension":[{"url":"urn:sample","valueString":"x"}]},"code":"HTEST"}""")]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST","extension":[{"url":"urn:sample","valueString":"x"}]}""")]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","_code":{"extension":[{"url":"urn:sample","valueString":"x"}]}}""")]
    public void GivenAnAllowedLabelWithAnExtensionOnItsSystemOrCode_WhenConverted_ThenItIsNotCarried(string label)
    {
        ShouldBeWithheld(Run(Labelled(Pressure(), label), Settings(Htest)));
    }

    [Fact]
    public void GivenTheOriginalSetIsMutatedAfterTheSettingsAndEngineAreBuilt_WhenConverted_ThenTheEngineKeepsItsSnapshot()
    {
        var original = new HashSet<SecurityLabel>(Htest);
        var settings = new ToOpenEhrSettings { CarriedSecurityLabels = original };
        var engine = new FhirConnectEngine(ToOpenEhrWalkTests.Repository(ToOpenEhrWalkTests.PressureMappings), null, [InboundTemplate.Template], settings);
        var confidentiality = new SecurityLabel("http://terminology.hl7.org/CodeSystem/v3-Confidentiality", "R");

        original.Add(confidentiality);
        var added = engine.ToOpenEhr(InboundHarness.Node(Labelled(Pressure(), ConfidentialityRJson)), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));
        original.Clear();
        var cleared = engine.ToOpenEhr(InboundHarness.Node(Labelled(Pressure(), HtestJson)), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));

        ShouldBeWithheld(added);
        ShouldBeConverted(cleared);
        settings.CarriedSecurityLabels.ShouldBe(Htest);
    }

    [Fact]
    public void GivenAContainedResourceWithOnlyAllowedLabels_WhenItsOwnerIsConverted_ThenTheOwnerPasses()
    {
        var json = WithContainedDevice(HtestJson);

        ShouldBeConverted(Run(json, Settings(Htest)));
    }

    [Theory]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"TREAT"}""")]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST"},{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}""")]
    public void GivenAContainedResourceWithALabelNotAllowed_WhenItsUnlabelledOwnerIsConverted_ThenTheOwnerIsWithheld(string labels)
    {
        var json = WithContainedDevice(labels);

        ShouldBeWithheld(Run(json, Settings(Htest)));
    }

    [Fact]
    public void GivenAContainedLabelAndTheDefaultSettings_WhenItsOwnerIsConverted_ThenTheOwnerIsWithheld()
    {
        var json = WithContainedDevice(HtestJson);

        ShouldBeWithheld(Run(json, ToOpenEhrSettings.Default));
    }

    [Theory]
    [InlineData(ConfidentialityRJson)]
    [InlineData(HtestJson)]
    [InlineData("")]
    public void GivenABundleHoldingContainedResourcesR4DoesNotDefineForIt_WhenConverted_ThenTheBundleIsRefusedAndNoEntryIsConverted(string labels)
    {
        // Unlike an Observation's (above), a Bundle's contained resources are not read, so their labels cannot be
        // checked: the Bundle is refused as a whole, as a resource whose contained resources cannot be read is.
        var bundle = $$$"""{"resourceType":"Bundle","type":"collection","contained":[{"resourceType":"Patient","id":"p","meta":{"security":[{{{labels}}}]}}],"entry":[{"resource":{{{Pressure()}}}}]}""";

        var result = Run(bundle, Settings(Htest));

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty(InboundHarness.Describe(result));
        var refusal = result.Issues.Where(issue => issue.FhirPath == "Bundle.contained").ShouldHaveSingleItem(InboundHarness.Describe(result));
        (refusal.Code, refusal.Category).ShouldBe((FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCategory.SourceData));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, Marker);
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
    }

    [Fact]
    public void GivenANestedBundleEntryHoldingContainedResources_WhenConverted_ThenOnlyThatEntryIsNotRead()
    {
        var nested = $$$"""{"resourceType":"Bundle","type":"collection","contained":[{"resourceType":"Patient","id":"p","meta":{"security":[{{{ConfidentialityRJson}}}]}}]}""";
        var bundle = $$$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{{{Pressure()}}}},{"resource":{{{nested}}}}]}""";

        var result = Run(bundle, Settings(Htest));

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120], InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.InvalidValue && issue.FhirPath == "Bundle.entry[1].resource.contained", InboundHarness.Describe(result));
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
    }

    [Fact]
    public void GivenALabelledBundleWhoseLabelIsAllowed_WhenItsEntriesAreConverted_ThenTheyPass()
    {
        var bundle = $$$"""{"resourceType":"Bundle","type":"collection","meta":{"security":[{{{HtestJson}}}]},"entry":[{"resource":{{{Pressure()}}}}]}""";

        ShouldBeConverted(Run(bundle, Settings(Htest)));
        InboundHarness.Select(InboundHarness.Value(Run(bundle, ToOpenEhrSettings.Default)), InboundTemplate.Observation).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnEntryWhoseLabelIsNotAllowedBesideAnAllowedOne_WhenConverted_ThenOnlyTheAllowedEntryIsConverted()
    {
        var allowed = ToOpenEhrWalkTests.Pressure("o1", 120, 80).Replace("\"status\":\"final\"", "\"meta\":{\"security\":[" + HtestJson + "]},\"status\":\"final\"", StringComparison.Ordinal);
        var other = ToOpenEhrWalkTests.Pressure("o2", 130, 85).Replace("\"status\":\"final\"", "\"meta\":{\"security\":[" + ConfidentialityRJson + "]},\"status\":\"final\"", StringComparison.Ordinal);
        var bundle = $$$"""{"resourceType":"Bundle","type":"collection","entry":[{"resource":{{{allowed}}}},{"resource":{{{other}}}}]}""";

        var result = Run(bundle, Settings(Htest));

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120]);
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem().FhirPath.ShouldBe("Bundle.entry[1].resource");
        InboundHarness.ShouldNotDisclose(result, Marker);
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
    }

    private static string ReferenceBundle(string labelJson) => """
        {"resourceType":"Bundle","type":"collection","entry":[
          {"fullUrl":"http://example.org/fhir/Observation/a","resource":{"resourceType":"Observation","id":"a","meta":{"security":[LABEL]},"status":"final",
            "code":{"text":"a-text"},"hasMember":[{"reference":"Observation/b"}]}},
          {"fullUrl":"http://example.org/fhir/Observation/b","resource":{"resourceType":"Observation","id":"b","status":"amended","code":{"text":"b-text"}}}]}
        """.Replace("LABEL", labelJson, StringComparison.Ordinal);

    private static FhirConnectResult<Composition> RunReferenceBundle(string labelJson, ToOpenEhrSettings settings)
    {
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", """
                - name: "member"
                  unidirectional: "fhir->openehr"
                  with: { fhir: "$resource.entry.resource.hasMember.resolve().code.text", openehr: "$composition/context/other_context[at0001]/items[at0002]" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));

        return new FhirConnectEngine(repository, null, [InboundTemplate.Template], settings)
            .ToOpenEhr(InboundHarness.Node(ReferenceBundle(labelJson)), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));
    }

    [Fact]
    public void GivenAResolveAcrossAResourceWithAnAllowedLabel_WhenConverted_ThenTheReadSucceeds()
    {
        var result = RunReferenceBundle(HtestJson, Settings(Htest));

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Note).ShouldBe(["b-text"], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld, InboundHarness.Describe(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAResolveAcrossAResourceWithoutAnAllowedLabel_WhenConverted_ThenTheReadIsStillRefused(bool defaultSettings)
    {
        var result = defaultSettings
            ? RunReferenceBundle(HtestJson, ToOpenEhrSettings.Default)
            : RunReferenceBundle(ConfidentialityRJson, Settings(Htest));

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem().FhirPath.ShouldBe("Bundle.entry[0].resource");
        InboundHarness.ShouldNotDisclose(result, Marker);
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
    }

    [Fact]
    public void GivenAVendoredKdsInputAndTheKdsSettings_WhenConverted_ThenItsLabelledResourcesAreNotWithheld()
    {
        // Smoke only: KDS toOpenEHR parity is 11.11. Every resource carries v3-ActReason|HTEST.
        var template = EngineFixtures.Template(EngineFixtures.KdsOpt);
        var context = PlanFixture.Context() with { TemplateId = template.TemplateId };
        var bytes = File.ReadAllBytes(RepoRoot.Combine("vendor/openfhir-fixtures/kds/laborbericht/toOpenEHR/input/DiagnosticReport-mii-exa-test-data-patient-3-labreport-1.json"));

        var allowed = new FhirConnectEngine(EngineFixtures.KdsRepository, null, [template], EngineFixtures.KdsSettings).ToOpenEhr(bytes, FhirVersion.R4, template.TemplateId, context);
        var denied = new FhirConnectEngine(EngineFixtures.KdsRepository, null, [template]).ToOpenEhr(bytes, FhirVersion.R4, template.TemplateId, context);

        allowed.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld, InboundHarness.Describe(allowed));
        allowed.Value.ShouldNotBeNull(InboundHarness.Describe(allowed)).Content.ShouldNotBeEmpty();
        denied.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld);
        (denied.Value?.Content ?? []).ShouldBeEmpty();
    }
}
