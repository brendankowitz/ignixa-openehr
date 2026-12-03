// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class SchemaValidationTests
{
    [Fact]
    public void GivenMappingWithMisspelledNameKey_WhenReading_ThenUnknownKeyAndMissingNameArePositioned()
    {
        var result = DocumentReading.ReadModel("""
              - nmae: systolic
                with:
                  fhir: $resource.component
            """);

        result.Document.ShouldBeNull();
        result.Issues.Select(i => (i.Severity, i.Code, i.File, i.Line, i.Column, i.Pointer)).ShouldBe(
            [
                (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnknownKey, DocumentReading.File, 10, 5, "/mappings/0/nmae"),
                (FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.MissingKey, DocumentReading.File, 10, 5, "/mappings/0"),
            ],
            ignoreOrder: true);
        result.Issues.Select(i => i.Message).ShouldBe(["unknown key 'nmae'", "missing required key 'name'"], ignoreOrder: true);
    }

    [Fact]
    public void GivenUnknownKeyInNestedFollowedByMapping_WhenReading_ThenPositionedAtThatKey()
    {
        var issue = DocumentReading.ReadModel("""
              - name: parent
                followedBy:
                  mappings:
                    - name: child
                      wiht:
                        fhir: code
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.UnknownKey, "/mappings/0/followedBy/mappings/0/wiht", 14, 11));
    }

    [Fact]
    public void GivenValueOfWrongType_WhenReading_ThenSchemaIssueAtItsKey()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                with:
                  fhir:
                    - not-a-string
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.Schema, "/mappings/0/with/fhir", 12, 7));
        issue.Message.ShouldStartWith("'fhir': ");
    }

    [Theory]
    [InlineData("253", 1)]
    [InlineData("\"253\"", 0)]
    [InlineData("'253'", 0)]
    public void GivenMetadataVersionScalar_WhenReading_ThenOnlyThePlainNumberViolatesTheStringType(string version, int expectedIssues)
    {
        var yaml = DocumentReading.ModelHeader.Replace("version: 1.0.0", $"version: {version}", StringComparison.Ordinal);

        var result = DocumentReading.Read(yaml);

        result.Issues.Count.ShouldBe(expectedIssues);
        if (expectedIssues == 1)
        {
            (result.Issues[0].Code, result.Issues[0].Pointer, result.Issues[0].Line).ShouldBe((FhirConnectIssueCodes.Schema, "/metadata/version", 5));
        }
    }

    [Fact]
    public void GivenMetadataWithoutName_WhenReading_ThenMissingKeyAtTheMetadataKey()
    {
        var yaml = DocumentReading.ModelHeader.Replace("  name: OBSERVATION.test.v1", "  # name removed", StringComparison.Ordinal);

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column, issue.Message).ShouldBe((FhirConnectIssueCodes.MissingKey, "/metadata", 3, 1, "missing required key 'name'"));
    }

    [Fact]
    public void GivenDocumentWithoutSpec_WhenReading_ThenMissingKeyAtTheRoot()
    {
        var issue = DocumentReading.Read("""
            grammar: FHIRConnect/v1.0.0
            type: model
            metadata:
              name: x
              version: 1.0.0
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column, issue.Message).ShouldBe((FhirConnectIssueCodes.MissingKey, string.Empty, 1, 1, "missing required key 'spec'"));
    }

    [Fact]
    public void GivenUnsupportedFhirVersion_WhenReading_ThenSchemaIssueAtTheVersion()
    {
        var yaml = DocumentReading.ModelHeader.Replace("version: R4", "version: R5", StringComparison.Ordinal);

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.Schema, "/spec/version", 8));
    }

    [Fact]
    public void GivenSlotArchetypeAndSlotContextTogether_WhenReading_ThenOneReadableMutualExclusionIssue()
    {
        var issue = DocumentReading.ReadModel("""
              - name: slot
                with:
                  fhir: $resource
                slotArchetype: CLUSTER.specimen.v1
                slotContext: IPS_problem.context
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.Schema, "/mappings/0", 10, 5));
        issue.Message.ShouldBe("slotArchetype and slotContext are mutually exclusive");
    }

    [Fact]
    public void GivenOpenEhrConditionWithBothTargetAttributeForms_WhenReading_ThenOneMutualExclusionIssue()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                openehrCondition:
                  targetRoot: $archetype
                  targetAttribute: items[at0001]
                  targetAttributes:
                    - items[at0002]
                  operator: not empty
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.Schema, "/mappings/0/openehrCondition", 11));
        issue.Message.ShouldBe("targetAttribute and targetAttributes are mutually exclusive");
    }

    [Fact]
    public void GivenOpenEhrConditionWithoutTargetAttribute_WhenReading_ThenOneMissingKeyIssue()
    {
        var issue = DocumentReading.ReadModel("""
              - name: m
                openehrCondition:
                  targetRoot: $archetype
                  operator: not empty
            """).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.MissingKey, "/mappings/0/openehrCondition"));
        issue.Message.ShouldBe("one of targetAttribute or targetAttributes is required");
    }

    [Theory]
    [InlineData("")]
    [InlineData("type: mapping\n")]
    [InlineData("type: 3\n")]
    public void GivenMissingOrUnknownType_WhenReading_ThenOnlyASchemaIssueAtType(string typeLine)
    {
        // Also lacks metadata and spec: no further validation runs without a known type.
        var issue = DocumentReading.Read("grammar: FHIRConnect/v1.0.0\n" + typeLine).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.Schema, "/type"));
    }

    [Fact]
    public void GivenSequenceRoot_WhenReading_ThenSchemaIssueAtTheRoot()
    {
        var issue = DocumentReading.Read("- a\n- b\n").SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.Schema, string.Empty, 1));
    }

    [Fact]
    public void GivenContextWithoutStart_WhenReading_ThenMissingKeyAtTheContext()
    {
        var issue = DocumentReading.Read("""
            grammar: FHIRConnect/v1.0.0
            type: context
            metadata:
              name: c
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
            context:
              profile:
                url: Bundle
              template:
                id: t
              archetypes:
                - a
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Message).ShouldBe((FhirConnectIssueCodes.MissingKey, "/context", 9, "missing required key 'start'"));
    }

    [Fact]
    public void GivenVeryLongUnknownKeyOverManyChildren_WhenReading_ThenOneShortIssueAndAllocationStaysBounded()
    {
        var key = new string('k', 200_000);
        var items = string.Join(",", Enumerable.Repeat("1", 2_000));
        DocumentReading.ReadModel("  - name: warm");

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = DocumentReading.ReadModel($"  - name: m\n    ? {key}\n    : [{items}]\n");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.ShouldBeLessThan(64L * 1024 * 1024);
        var issue = result.SingleIssue();
        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.UnknownKey, "/mappings/0/" + key, 11, 7));
        issue.Message.Length.ShouldBeLessThan(100);
    }

    [Fact]
    public void GivenContextWithUnknownScope_WhenReading_ThenSchemaIssueAtScope()
    {
        var issue = DocumentReading.Read("""
            grammar: FHIRConnect/v1.0.0
            type: context
            metadata:
              name: c
              version: 1.0.0
            spec:
              system: FHIR
              version: R4
            context:
              scope: nested
              profile:
                url: Bundle
              template:
                id: t
              archetypes:
                - a
              start: a
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.Schema, "/context/scope", 10));
    }
}
