// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// F-11.7a: a flood of earlier issues never hides why the whole source was refused. Each source below first fills the
/// issue list with members the R4 schema does not define, and where the refusal is a limit, also spends the reserved
/// limit slot on a resource with too many contained resources, before the source is refused. The refusal is listed
/// within the cap, after the summary has taken its slot.
/// </summary>
public class ToOpenEhrRefusalFloodTests
{
    private const string Subject = "urn:uuid:9b1c3f52-1d1e-4a5b-8c3d-2e4f5a6b7c8d";
    private const string IdentityMessage = "the resource's id, metadata or contained resources do not have their R4 JSON form, so the resource is not read";

    // More issues than the list holds, all ordinary: a member the R4 schema does not define, reported at its resource.
    private static readonly string Flood = string.Concat(Enumerable.Range(0, 300).Select(i => string.Create(CultureInfo.InvariantCulture, $",\"x{i}\":1")));

    // A resource past MaxContained: its input-limit warning takes the reserved limit slot once the flood has filled the list.
    private static readonly string TooManyContained = "\"contained\":[" + string.Join(",", Enumerable.Range(0, SourceLimits.MaxContained + 1).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"resourceType\":\"Basic\",\"id\":\"c{i}\"}}"))) + "]";

    [Fact]
    public void GivenAFloodOfIssues_WhenTheSourceNamesTwoSubjects_ThenTheMixedSubjectRefusalIsListed()
    {
        var result = Run($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"a","status":"final","code":{"text":"a"},"subject":{"reference":"Patient/a"}{{{{Flood}}}}}},
              {"resource":{"resourceType":"Observation","id":"b","status":"final","code":{"text":"b"},"subject":{"reference":"Patient/b"}}}]}
            """);

        var refusal = Refusal(result, FhirConnectIssueCodes.InvalidValue, "Bundle.entry");
        refusal.Message.ShouldBe("the resources of the source name more than one subject, so none of them is read");
        refusal.Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        refusal.Category.ShouldBe(FhirConnectIssueCategory.SourceData);
    }

    [Fact]
    public void GivenAFloodOfIssuesAndASpentLimitSlot_WhenTheSubjectsCannotBeComparedWithinTheWork_ThenThatRefusalIsListed()
    {
        // 80 subjects resolve to one Patient with 2,000 identifiers: each costs about 4,000 steps of the 250,000.
        var identifiers = string.Join(",", Enumerable.Range(0, 2_000).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"system\":\"urn:example:id\",\"value\":\"v{i}\"}}")));
        var observations = string.Concat(Enumerable.Range(0, 80).Select(i => string.Create(CultureInfo.InvariantCulture,
            $",{{\"resource\":{{\"resourceType\":\"Observation\",\"id\":\"o{i}\",\"status\":\"final\",\"code\":{{\"text\":\"o\"}},\"subject\":{{\"reference\":\"{Subject}\"}}}}}}")));
        var result = Run($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"flood","status":"final","code":{"text":"f"},"subject":{"reference":"{{{{Subject}}}}"}{{{{Flood}}}}}},
              {"resource":{"resourceType":"Observation","id":"full","status":"final","code":{"text":"c"},{{{{TooManyContained}}}}}},
              {"fullUrl":"{{{{Subject}}}}","resource":{"resourceType":"Patient","id":"p","identifier":[{{{{identifiers}}}}]}}{{{{observations}}}}]}
            """);

        var refusal = Refusal(result, FhirConnectIssueCodes.InputLimit, "Bundle.entry");
        refusal.Message.ShouldStartWith("the subjects of the source cannot be compared within");
        refusal.Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        refusal.Category.ShouldBe(FhirConnectIssueCategory.Limit);
    }

    [Fact]
    public void GivenAFloodOfIssuesAndASpentLimitSlot_WhenAdmissionStopsAtTheResourceLimit_ThenThatRefusalIsListed()
    {
        var entries = string.Concat(Enumerable.Range(0, SourceLimits.MaxResources + 1).Select(i => string.Create(CultureInfo.InvariantCulture, $",{{\"resource\":{{\"resourceType\":\"Basic\",\"id\":\"b{i}\"}}}}")));
        var result = Run($$$$"""
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Observation","id":"flood","status":"final","code":{"text":"f"}{{{{Flood}}}}}},
              {"resource":{"resourceType":"Observation","id":"full","status":"final","code":{"text":"c"},{{{{TooManyContained}}}}}}{{{{entries}}}}]}
            """);

        var refusal = Refusal(result, FhirConnectIssueCodes.InputLimit, "Bundle.entry");
        refusal.Message.ShouldBe(string.Create(CultureInfo.InvariantCulture, $"the source has more than {SourceLimits.MaxResources} entries and resources besides its root, so none of it is read"));
        refusal.Severity.ShouldBe(FhirConnectIssueSeverity.Error);
        refusal.Category.ShouldBe(FhirConnectIssueCategory.Limit);
    }

    [Fact]
    public void GivenAFloodOfIssues_WhenTheRootsOwnIdHasNoR4Form_ThenTheRootsRefusalIsListed()
    {
        var result = Run($$"""{"resourceType":"Observation","id":5,"status":"final","code":{"text":"o"}{{Flood}}}""");

        var refusal = Refusal(result, FhirConnectIssueCodes.InvalidValue, "Observation.id");
        refusal.Message.ShouldBe(IdentityMessage);
        refusal.Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
        refusal.Category.ShouldBe(FhirConnectIssueCategory.SourceData);
    }

    [Theory]
    [InlineData("""{"resourceType":"Patient","id":5}""", "Observation.contained[0].id")]
    [InlineData("""{"status":"final"}""", "Observation.contained[0]")]
    public void GivenAFloodOfIssues_WhenAResourceTheRootContainsHasNoR4Form_ThenWhyItIsNotReadIsListedAsTheRefusal(string contained, string fhirPath)
    {
        var result = Run($$"""{"resourceType":"Observation","id":"o","status":"final","code":{"text":"o"},"contained":[{{contained}}]{{Flood}}}""");

        var refusal = Refusal(result, FhirConnectIssueCodes.InvalidValue, fhirPath);
        refusal.Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
        refusal.Category.ShouldBe(FhirConnectIssueCategory.SourceData);
    }

    [Fact]
    public void GivenAFloodOfIssues_WhenTheRootContainsTooManyResources_ThenTheRootsRefusalIsListed()
    {
        // The root's own limit refusal: listed in the reserved limit slot, as it already was before F-11.7a.
        var result = Run($$"""{"resourceType":"Observation","id":"o","status":"final","code":{"text":"o"},{{TooManyContained}}{{Flood}}}""");

        var refusal = Refusal(result, FhirConnectIssueCodes.InputLimit, "Observation.contained");
        refusal.Message.ShouldBe(string.Create(CultureInfo.InvariantCulture, $"the resource contains more than {SourceLimits.MaxContained} resources, so it is not read"));
        refusal.Category.ShouldBe(FhirConnectIssueCategory.Limit);
    }

    private static FhirConnectResult<Composition> Run(string json) =>
        InboundHarness.Engine(InboundHarness.Repository(PlanTemplate.BareTemplateId, "openEHR-EHR-COMPOSITION.plan_bare.v1", "Observation", string.Empty), PlanTemplate.BareTemplate)
            .ToOpenEhr(Encoding.UTF8.GetBytes(json), Abstractions.FhirVersion.R4, PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

    // The refusal is listed once, within the cap, beside the summary; nothing of the source reached the composition.
    private static FhirConnectIssue Refusal(FhirConnectResult<Composition> result, string code, string fhirPath)
    {
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        result.Issues.Count.ShouldBeLessThanOrEqualTo(SourceLimits.MaxIssues);
        result.Issues.ShouldContain(issue => issue.Message == "more issues were found than are listed; the fidelity still counts them", InboundHarness.Describe(result));
        (InboundHarness.Value(result).Content ?? []).ShouldBeEmpty();
        return result.Issues.Where(issue => issue.Code == code && issue.FhirPath == fhirPath).ShouldHaveSingleItem(InboundHarness.Describe(result));
    }
}
