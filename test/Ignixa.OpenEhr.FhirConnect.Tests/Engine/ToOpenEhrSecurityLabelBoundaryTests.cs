// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.SecurityLabelHarness;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The security-label allow-list at the boundaries a labelled resource can be reached across (fix round 1): every
/// ingress, a Bundle's entries, a <c>resolve()</c> target and its holder, an embedded resource and its owner, and a
/// copied wrapper. Each case asserts the literal output, the exact value-free issue path and, where a fragment is
/// blocked, that the converter was never called. Malformed metadata is pinned apart from policy denial, so an
/// admission rejection cannot stand in for a policy check.
/// </summary>
public class ToOpenEhrSecurityLabelBoundaryTests
{
    private static string Pressure(string id, params string[] labels) =>
        ToOpenEhrWalkTests.Pressure(id, 120, 80).Replace("\"status\":\"final\"", Meta(labels) + "\"status\":\"final\"", StringComparison.Ordinal);

    private static string Bundle(params string[] entryResources) =>
        "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":[" + string.Join(",", entryResources.Select(resource => "{\"resource\":" + resource + "}")) + "]}";

    private static FhirConnectResult<Composition> RunObservation(string json, SourceIngress ingress, ToOpenEhrSettings? settings = null) =>
        Convert(Build("Observation", ToOpenEhrWalkTests.PressureMappings, settings ?? HtestSettings), json, ingress);

    private static void ShouldBeWithheldAt(FhirConnectResult<Composition> result, string path)
    {
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem(InboundHarness.Describe(result)).FhirPath.ShouldBe(path);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "ActReason");
        InboundHarness.ShouldNotDisclose(result, "HTEST");
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
        InboundHarness.ShouldNotDisclose(result, "SECRET");
    }

    private static void ShouldNotBeWithheld(FhirConnectResult<Composition> result) =>
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld, InboundHarness.Describe(result));

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAnAllowedLabel_WhenConvertedThroughAnyIngress_ThenItsValueIsMapped(SourceIngress ingress)
    {
        var result = RunObservation(Pressure("o1", HtestJson), ingress);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120], InboundHarness.Describe(result));
        ShouldNotBeWithheld(result);
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAnAllowedLabelBesideAnotherInTheSameMeta_WhenConvertedThroughAnyIngress_ThenTheResourceIsWithheld(SourceIngress ingress)
    {
        var result = RunObservation(Pressure("o1", HtestJson, ConfidentialityRJson), ingress);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty(InboundHarness.Describe(result));
        ShouldBeWithheldAt(result, "Observation");
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenTheDefaultSettings_WhenALabelledResourceIsConvertedThroughAnyIngress_ThenItIsWithheld(SourceIngress ingress)
    {
        var result = RunObservation(Pressure("o1", HtestJson), ingress, ToOpenEhrSettings.Default);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty(InboundHarness.Describe(result));
        ShouldBeWithheldAt(result, "Observation");
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAnAllowedEntryBesideAMixedLabelEntry_WhenConvertedThroughAnyIngress_ThenOnlyTheAllowedEntryIsConverted(SourceIngress ingress)
    {
        var result = RunObservation(Bundle(Pressure("o1", HtestJson), Pressure("o2", HtestJson, ConfidentialityRJson)), ingress);

        ToOpenEhrWalkTests.Magnitudes(InboundHarness.Value(result), InboundTemplate.Systolic).ShouldBe([120], InboundHarness.Describe(result));
        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldHaveSingleItem();
        ShouldBeWithheldAt(result, "Bundle.entry[1].resource");
    }

    // The reference holder (entry 0) and the target (entry 1) carry the given labels.
    private static string References(string[] holder, string[] target) =>
        Bundle(
            "{\"resourceType\":\"Observation\",\"id\":\"a\"," + Meta(holder) + "\"status\":\"final\",\"code\":{\"text\":\"a-text\"},\"hasMember\":[{\"reference\":\"Observation/b\"}]}",
            "{\"resourceType\":\"Observation\",\"id\":\"b\"," + Meta(target) + "\"status\":\"amended\",\"code\":{\"text\":\"b-text\"}}")
        .Replace("{\"resource\":{\"resourceType\":\"Observation\",\"id\":\"a\"", "{\"fullUrl\":\"http://example.org/fhir/Observation/a\",\"resource\":{\"resourceType\":\"Observation\",\"id\":\"a\"", StringComparison.Ordinal)
        .Replace("{\"resource\":{\"resourceType\":\"Observation\",\"id\":\"b\"", "{\"fullUrl\":\"http://example.org/fhir/Observation/b\",\"resource\":{\"resourceType\":\"Observation\",\"id\":\"b\"", StringComparison.Ordinal);

    private const string ResolveMember = """
        - name: "member"
          unidirectional: "fhir->openehr"
          with: { fhir: "$resource.entry.resource.hasMember.resolve().code.text", openehr: "$composition/context/other_context[at0001]/items[at0002]" }
        """;

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAResolveFromAnAllowedHolderToAnAllowedTarget_WhenConvertedThroughAnyIngress_ThenTheTargetsTextIsMapped(SourceIngress ingress)
    {
        var result = Convert(Build("Bundle", ResolveMember, HtestSettings), References([HtestJson], [HtestJson]), ingress);

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Note).ShouldBe(["b-text"], InboundHarness.Describe(result));
        ShouldNotBeWithheld(result);
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAResolveToATargetWithAMixedLabelSet_WhenConvertedThroughAnyIngress_ThenTheReadIsRefusedAtTheTarget(SourceIngress ingress)
    {
        var result = Convert(Build("Bundle", ResolveMember, HtestSettings), References([HtestJson], [HtestJson, ConfidentialityRJson]), ingress);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        ShouldBeWithheldAt(result, "Bundle.entry[1].resource");
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAResolveFromAMixedLabelHolder_WhenConvertedThroughAnyIngress_ThenTheReadIsRefusedAtTheHolder(SourceIngress ingress)
    {
        var result = Convert(Build("Bundle", ResolveMember, HtestSettings), References([HtestJson, ConfidentialityRJson], [HtestJson]), ingress);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        ShouldBeWithheldAt(result, "Bundle.entry[0].resource");
    }

    // An Observation embedded in a Parameters entry: the owner and the embedded resource carry the given labels.
    private static string Embedded(string[] owner, string[] embedded) =>
        Bundle("{\"resourceType\":\"Parameters\"," + Meta(owner) + "\"parameter\":[{\"name\":\"item\",\"resource\":{\"resourceType\":\"Observation\","
            + Meta(embedded) + "\"status\":\"final\",\"code\":{\"text\":\"nested-text\"}}}]}");

    private const string NestedText = """
        - name: "nested"
          unidirectional: "fhir->openehr"
          with: { fhir: "$resource.entry.resource.parameter.resource.code.text", openehr: "$composition/context/other_context[at0001]/items[at0002]" }
        """;

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAnEmbeddedResourceAndItsOwnerWithAllowedLabels_WhenConvertedThroughAnyIngress_ThenTheEmbeddedTextIsMapped(SourceIngress ingress)
    {
        var result = Convert(Build("Bundle", NestedText, HtestSettings), Embedded([HtestJson], [HtestJson]), ingress);

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Note).ShouldBe(["nested-text"], InboundHarness.Describe(result));
        ShouldNotBeWithheld(result);
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAnEmbeddedResourceWithAMixedLabelSet_WhenItsAllowedOwnerIsRead_ThenTheEmbeddedResourceIsWithheld(SourceIngress ingress)
    {
        var result = Convert(Build("Bundle", NestedText, HtestSettings), Embedded([HtestJson], [HtestJson, ConfidentialityRJson]), ingress);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        ShouldBeWithheldAt(result, "Bundle.entry[0].resource.parameter[0].resource");
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAnAllowedEmbeddedResourceInAMixedLabelOwner_WhenRead_ThenTheOwnerWithholdsIt(SourceIngress ingress)
    {
        var result = Convert(Build("Bundle", NestedText, HtestSettings), Embedded([HtestJson, ConfidentialityRJson], [HtestJson]), ingress);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        ShouldBeWithheldAt(result, "Bundle.entry[0].resource");
    }

    private const string CopyWrapper = """
        - name: "wrapper"
          unidirectional: "fhir->openehr"
          with: { fhir: "$resource.entry.first()", openehr: "$composition/context/other_context[at0001]/items[at0002]" }
        """;

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAWrapperCopyHoldingAMixedLabelResource_WhenConvertedThroughAnyIngress_ThenTheConverterIsNeverCalled(SourceIngress ingress)
    {
        var converter = new InboundConverter();

        var result = Convert(Build("Bundle", CopyWrapper, HtestSettings, converter), Bundle(Pressure("o1", HtestJson, ConfidentialityRJson)), ingress);

        converter.Calls.ShouldBe(0, InboundHarness.Describe(result));
        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        ShouldBeWithheldAt(result, "Bundle.entry[0].resource");
    }

    [Theory]
    [InlineData(SourceIngress.Node)]
    [InlineData(SourceIngress.Utf8)]
    [InlineData(SourceIngress.Element)]
    public void GivenAWrapperCopyHoldingAnAllowedLabelResource_WhenConvertedThroughAnyIngress_ThenTheConverterReceivesIt(SourceIngress ingress)
    {
        var converter = new InboundConverter();

        var result = Convert(Build("Bundle", CopyWrapper, HtestSettings, converter), Bundle(Pressure("o1", HtestJson)), ingress);

        converter.Calls.ShouldBeGreaterThan(0, InboundHarness.Describe(result));
        ShouldNotBeWithheld(result);
    }

    // Shapes the reader's admission refuses (not an R4 Coding, or a Coding without its R4 JSON form): the resource is not
    // read at all, reported as invalid-value, and the policy is never asked.
    [Theory]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":42}""")]
    [InlineData("""{"system":["http://terminology.hl7.org/CodeSystem/v3-ActReason"],"code":"HTEST"}""")]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":null}""")]
    [InlineData("""{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST "}""")]
    [InlineData("""{}""")]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    [InlineData("\"HTEST\"")]
    public void GivenMetadataTheAdmissionRefuses_WhenConverted_ThenItIsAnInvalidValueNotAPolicyDenial(string label)
    {
        var result = RunObservation(Pressure("o1", label), SourceIngress.Node);

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Observation).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.InvalidValue && (issue.FhirPath ?? string.Empty).StartsWith("Observation.meta.security", StringComparison.Ordinal), InboundHarness.Describe(result));
        ShouldNotBeWithheld(result);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "ActReason");
    }
}
