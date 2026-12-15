// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A protected resource's mere presence must not decide a read (DECISION p11-labels, fix round 1): a collection
/// predicate that consumes a resource the policy withholds, even without looking into it, refuses the read, while an
/// unlabelled wrapper navigated around it stays readable.
/// </summary>
public class ToOpenEhrSecurityLabelPresenceTests
{
    private const string Htest = """{"system":"http://terminology.hl7.org/CodeSystem/v3-ActReason","code":"HTEST"}""";
    private const string Confidentiality = """{"system":"http://terminology.hl7.org/CodeSystem/v3-Confidentiality","code":"R"}""";
    private const string Constant = "an entry exists";

    // A Bundle whose own label is allowed, holding two Observations with the given labels.
    private static string Bundle(string firstLabel, string secondLabel) =>
        "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"meta\":{\"security\":[" + Htest + "]},\"entry\":[" + Entry("a", firstLabel) + "," + Entry("b", secondLabel) + "]}";

    private static string Entry(string id, string label) =>
        "{\"resource\":{\"resourceType\":\"Observation\",\"id\":\"" + id + "\",\"meta\":{\"security\":[" + label + "]},\"status\":\"final\",\"code\":{\"text\":\"SECRET-" + id + "\"}}}";

    private static FhirConnectResult<Composition> Run(string selector, string bundle)
    {
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", $$"""
                - name: "presence"
                  unidirectional: "fhir->openehr"
                  with: { fhir: "{{selector}}", openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "{{Constant}}" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));
        var settings = new ToOpenEhrSettings { CarriedSecurityLabels = new HashSet<SecurityLabel> { EngineFixtures.HtestLabel } };

        return new FhirConnectEngine(repository, null, [InboundTemplate.Template], settings)
            .ToOpenEhr(InboundHarness.Node(bundle), InboundTemplate.TemplateId, InboundHarness.Context(InboundTemplate.TemplateId));
    }

    private static string Selector(string criterion) => "$resource.entry.where(" + criterion + ").first()";

    [Theory]
    [InlineData("resource.exists()")]
    [InlineData("resource.empty()")]
    [InlineData("resource.is(Observation)")]
    [InlineData("resource and true")]
    [InlineData("resource or false")]
    public void GivenAFilterThatOnlyTestsAWithheldResourcesPresence_WhenConverted_ThenTheReadIsRefusedAndNoConstantIsWritten(string criterion)
    {
        var result = Run(Selector(criterion), Bundle(Htest, Confidentiality));

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldHaveSingleItem(InboundHarness.Describe(result)).FhirPath.ShouldBe("Bundle.entry[1].resource");
        InboundHarness.ShouldNotDisclose(result, "SECRET");
        InboundHarness.ShouldNotDisclose(result, "Confidentiality");
    }

    [Theory]
    [InlineData("resource.exists()")]
    [InlineData("resource.is(Observation)")]
    [InlineData("resource and true")]
    [InlineData("resource or false")]
    public void GivenTheSameFilterOverEntriesWhoseLabelsAreAllAllowed_WhenConverted_ThenTheConstantIsWritten(string criterion)
    {
        var result = Run(Selector(criterion), Bundle(Htest, Htest));

        ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Note).ShouldBe([Constant], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAnEmptyTestOverEntriesWhoseLabelsAreAllAllowed_WhenConverted_ThenNothingIsWrittenAndNothingIsWithheld()
    {
        var result = Run(Selector("resource.empty()"), Bundle(Htest, Htest));

        InboundHarness.Select(InboundHarness.Value(result), InboundTemplate.Note).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld, InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenOrdinaryWrapperNavigationAroundAWithheldResource_WhenConverted_ThenTheWrapperIsStillReadable()
    {
        // The wrapper is the unlabelled Bundle's: selecting entries without using their resources as evidence is allowed.
        var result = Run("$resource.entry.first()", Bundle(Htest, Confidentiality));

        result.Issues.Where(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBeEmpty(InboundHarness.Describe(result));
    }
}
