// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// R11b-1: a mapping's selector that reaches an element admission dropped (for example in a <c>where</c> filter) may
/// select on data it could not see, as a condition may. Like a selector with a schema miss, it dispatches nothing, with a
/// positioned, value-free issue; so does every selector once more elements were dropped than are retained.
/// </summary>
public class ToOpenEhrRejectedSelectorTests
{
    private const string Matched = "matched";

    [Theory]
    [InlineData("$resource.entry.where(resource.issued.empty())", "\"issued\":{\"x\":1},", "Bundle.entry[0].resource.issued")]
    [InlineData("$resource.entry.where((resource).issued.empty())", "\"issued\":{\"x\":1},", "Bundle.entry[0].resource.issued")]
    [InlineData("$resource.entry.resource.ofType(Observation).where(issued.empty())", "\"issued\":{\"x\":1},", "Bundle.entry[0].resource.issued")]
    [InlineData("$resource.entry.where(resource.status.empty())", "\"status\":{\"v\":\"final\"},", "Bundle.entry[0].resource.status")]
    public void GivenASelectorFilteringOnAnElementAdmissionDropped_WhenConverted_ThenItDispatchesNothingWithAPositionedIssue(string selector, string member, string fhirPath)
    {
        var result = Run(selector, member);

        Notes(result).ShouldBeEmpty(InboundHarness.Describe(result));
        var issue = result.Issues.Where(issue => issue.MappingName == "probe").ShouldHaveSingleItem(InboundHarness.Describe(result));
        (issue.Code, issue.Category, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCategory.SourceData, fhirPath));
        issue.Line.ShouldBeGreaterThan(0);
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
        InboundHarness.ShouldNotDisclose(result, "\"v\"");
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("\"issued\":\"2024-03-01T10:00:00+01:00\",", false)]
    public void GivenAnAbsentOrValidElement_WhenASelectorFiltersOnIt_ThenPresenceDecidesWithoutAnIssue(string member, bool written)
    {
        var result = Run("$resource.entry.where(resource.issued.empty())", member);

        Notes(result).ShouldBe(written ? [Matched] : [], InboundHarness.Describe(result));
        result.Issues.ShouldNotContain(issue => issue.MappingName == "probe", InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenMoreDroppedElementsThanAreRetained_WhenASelectorFiltersOnAnAbsentElement_ThenItDispatchesNothing()
    {
        // Each note's text is a number: one dropped position per note, none of them on the selector's path.
        var notes = string.Join(",", Enumerable.Range(0, SourceLimits.MaxRejectedPositions + 1).Select(i => string.Create(CultureInfo.InvariantCulture, $"{{\"text\":{i}}}")));

        var result = Run("$resource.entry.where(resource.issued.empty())", "\"note\":[" + notes + "],");

        Notes(result).ShouldBeEmpty(InboundHarness.Describe(result));
        result.Issues.ShouldContain(issue => issue.Code == FhirConnectIssueCodes.InputLimit && issue.Category == FhirConnectIssueCategory.Limit, InboundHarness.Describe(result));
        result.Fidelity.ShouldBe(Fidelity.Unmapped);
    }

    private static FhirConnectResult<Composition> Run(string selector, string member)
    {
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", InboundTemplate.CompositionArchetype, "Bundle", $$"""
                - name: "probe"
                  unidirectional: "fhir->openehr"
                  with: { fhir: "{{selector}}", openehr: "$composition/context/other_context[at0001]/items[at0002]", value: "{{Matched}}" }
                """),
            EngineHarness.Context("start", ["start"], templateId: InboundTemplate.TemplateId));
        // A replacement status takes the place of the valid one, so the entry has one status member.
        var status = member.StartsWith("\"status\":", StringComparison.Ordinal) ? string.Empty : "\"status\":\"final\",";
        var json = "{\"resourceType\":\"Bundle\",\"type\":\"collection\",\"entry\":[{\"resource\":{\"resourceType\":\"Observation\",\"id\":\"o1\"," + member + status + "\"code\":{\"text\":\"bp\"}}}]}";

        return InboundHarness.Run(repository, InboundTemplate.Template, json);
    }

    private static string?[] Notes(FhirConnectResult<Composition> result) => ToOpenEhrWalkTests.Texts(InboundHarness.Value(result), InboundTemplate.Note);
}
