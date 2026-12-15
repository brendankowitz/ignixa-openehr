// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The F130 issue category (DECISION F-11.10a): a caller tells configuration diagnostics from lost source data and from
/// per-call limits by <see cref="FhirConnectIssue.Category"/>, not by code. The blood pressure and KDS acceptance tests pin
/// the categories of every vendored diagnostic; these cover the other kinds of site, one each.
/// </summary>
public class ToOpenEhrIssueCategoryTests
{
    private const string Observation = """{"resourceType":"Observation","id":"o1"}""";

    private static FhirConnectRepository BareRepository() =>
        InboundHarness.Repository(PlanTemplate.BareTemplateId, "openEHR-EHR-COMPOSITION.plan_bare.v1", "Observation", string.Empty);

    [Fact]
    public void GivenTheCallsOwnFatals_WhenConverted_ThenTheyAreConfiguration()
    {
        var engine = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate);

        var mismatch = engine.ToOpenEhr(InboundHarness.Node(Observation), PlanTemplate.BareTemplateId, InboundHarness.Context("another.template.v1"));
        var unknown = new FhirConnectEngine(BareRepository()).ToOpenEhr(InboundHarness.Node(Observation), PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        Categorized(mismatch).ShouldBe([(FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCategory.Configuration)]);
        Categorized(unknown).ShouldBe([(FhirConnectIssueCodes.TemplateNotFound, FhirConnectIssueCategory.Configuration)]);
    }

    [Fact]
    public void GivenMappingFilesThatDoNotLoad_WhenLoaded_ThenEveryLoadIssueIsConfiguration()
    {
        var load = FhirConnectRepository.Load([new FhirConnectSource("broken.yml", "grammar: [")]);

        load.Issues.ShouldNotBeEmpty();
        load.Issues.ShouldAllBe(issue => issue.Category == FhirConnectIssueCategory.Configuration);
    }

    [Fact]
    public void GivenASourceTheEngineDoesNotRead_WhenConverted_ThenItsRefusalIsSourceData()
    {
        var engine = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate);

        var r5 = engine.ToOpenEhr(InboundHarness.Node(Observation, FhirVersion.R5), PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));
        var notAResource = engine.ToOpenEhr(Encoding.UTF8.GetBytes("""{"id":"o1"}"""), FhirVersion.R4, PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        Categorized(r5).ShouldBe([(FhirConnectIssueCodes.UnsupportedFhirVersion, FhirConnectIssueCategory.SourceData)]);
        Categorized(notAResource).ShouldBe([(FhirConnectIssueCodes.InvalidValue, FhirConnectIssueCategory.SourceData)]);
    }

    [Fact]
    public void GivenASourcePastAPerCallLimit_WhenConverted_ThenItsRefusalIsLimit()
    {
        var deep = """{"resourceType":"Observation","id":"o1","note":""" + new string('[', SourceLimits.MaxDepth + 1) + new string(']', SourceLimits.MaxDepth + 1) + "}";

        var result = InboundHarness.Engine(BareRepository(), PlanTemplate.BareTemplate)
            .ToOpenEhr(Encoding.UTF8.GetBytes(deep), FhirVersion.R4, PlanTemplate.BareTemplateId, InboundHarness.Context(PlanTemplate.BareTemplateId));

        Categorized(result).ShouldBe([(FhirConnectIssueCodes.InputLimit, FhirConnectIssueCategory.Limit)]);
    }

    [Fact]
    public void GivenAFhirPathReadOutsideTheDialect_WhenConverted_ThenItIsConfiguration()
    {
        var mappings = ToOpenEhrWalkTests.PressureMappings + """

            - name: "unreadable"
              unidirectional: "fhir->openehr"
              with: { fhir: "$resource.descendants()", openehr: "$archetype/data[at0001]/events[at0002]/data[at0003]/items[at0007]" }
            """;

        var result = ToOpenEhrWalkTests.Run(mappings, ToOpenEhrWalkTests.Pressure("o1", 120, 80));

        result.Issues.Where(issue => issue.MappingName == "unreadable").Select(issue => (issue.Code, issue.Category))
            .ShouldBe([(FhirConnectIssueCodes.FhirPath, FhirConnectIssueCategory.Configuration)], InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenAMappingConstantThatDoesNotConvert_WhenConverted_ThenItsDataTypeIssueIsConfiguration()
    {
        // The constant is the mapping's own value, not the source's: its failure is configuration, unlike a source value's.
        var mappings = ToOpenEhrWalkTests.PressureMappings + """

            - name: "constant"
              unidirectional: "fhir->openehr"
              type: "DATETIME"
              with: { openehr: "$archetype/data[at0001]/events[at0002]/time", value: "not a date" }
            """;

        var result = ToOpenEhrWalkTests.Run(mappings, ToOpenEhrWalkTests.Pressure("o1", 120, 80));

        result.Issues.Where(issue => issue.MappingName == "constant").Select(issue => (issue.Code, issue.Category)).Distinct()
            .ShouldBe([(FhirConnectIssueCodes.DataType, FhirConnectIssueCategory.Configuration)], InboundHarness.Describe(result));
    }

    [Fact]
    public void GivenMoreIssuesThanAreListed_WhenTheListIsFull_ThenTheSummaryIsLimit()
    {
        var diagnostics = new SourceDiagnostics();
        for (var i = 0; i < SourceLimits.MaxIssues; i++)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Warning, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnmappedSource, "ordinary", null, Fidelity.Lossy);
        }

        diagnostics.Issues[^1].ShouldSatisfyAllConditions(
            summary => summary.Code.ShouldBe(FhirConnectIssueCodes.InputLimit),
            summary => summary.Category.ShouldBe(FhirConnectIssueCategory.Limit));
    }

    [Fact]
    public void GivenAnOpenEhrToFhirIssue_WhenReturned_ThenItIsUnclassifiedInV01()
    {
        var result = new FhirConnectEngine(BareRepository()).ToFhir(EngineHarness.TestComposition(), "no.such.template.v1", new ToFhirContext());

        Categorized(result).ShouldBe([(FhirConnectIssueCodes.TemplateNotFound, FhirConnectIssueCategory.Unclassified)]);
    }

    [Fact]
    public void GivenATemplateMappedByTwoRootContexts_WhenMappedToFhir_ThenItsAmbiguityIsConfigurationAsAtLoad()
    {
        // The one exception to Unclassified in openEHR → FHIR: the issue is built at the loaded root contexts' positions,
        // as a load issue is, and says nothing about the composition.
        var repository = EngineHarness.Load(
            EngineHarness.MapModel("start", EngineHarness.ObservationArchetype, "Observation", string.Empty),
            EngineHarness.Context("start", ["start"], name: "T1", templateId: "T"),
            EngineHarness.Context("start", ["start"], name: "T2", templateId: "T"));

        var result = EngineHarness.Run(repository, EngineHarness.TestComposition());

        Categorized(result).ShouldBe([(FhirConnectIssueCodes.AmbiguousTemplate, FhirConnectIssueCategory.Configuration)]);
    }

    private static (string Code, FhirConnectIssueCategory Category)[] Categorized<T>(FhirConnectResult<T> result)
        where T : class => [.. result.Issues.Select(issue => (issue.Code, issue.Category))];
}
