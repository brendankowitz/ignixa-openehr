// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// spec.extends, appendTo and the append/overwrite methods only act in an extension file, on its top-level mappings.
/// Anywhere else they would be kept and silently ignored, so they are rejected. The legacy <c>extension: add</c>
/// markers that mapping-lib models carry stay tolerated.
/// </summary>
public class ExtensionKeyPlacementTests
{
    private const string ExtensionHeader =
        "grammar: FHIRConnect/v1.0.0\ntype: extension\nmetadata:\n  name: EXT.test\n  version: 1.0.0\n"
        + "spec:\n  system: FHIR\n  version: R4\n  extends: OBSERVATION.test.v1\nmappings:\n";

    [Fact]
    public void GivenExtensionWithSpecUnidirectional_WhenReading_ThenFatalInvalidValueAtTheKey()
    {
        var yaml = ExtensionHeader.Replace("mappings:\n", "  unidirectional: openehr->fhir\nmappings:\n", StringComparison.Ordinal) + "- name: m\n  extension: add\n";

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/spec/unidirectional", 10, 3));
        issue.Message.ShouldContain("put unidirectional on the mappings");
    }

    [Fact]
    public void GivenContextWithSpecUnidirectional_WhenReading_ThenFatalInvalidValueAtTheKey()
    {
        var context = MappingFiles.ContextFile("C", "OBSERVATION.o", ["OBSERVATION.o"]).Content
            .Replace("  version: R4\n", "  version: R4\n  unidirectional: openehr->fhir\n", StringComparison.Ordinal);

        var issue = DocumentReading.Read(context).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/spec/unidirectional", 9, 3));
        issue.Message.ShouldContain("not supported on contexts");
    }

    [Theory]
    [InlineData("  openEhrConfig:\n    archetype: openEHR-EHR-OBSERVATION.test.v1\n", "/spec/openEhrConfig")]
    [InlineData("  fhirConfig:\n    structureDefinition: http://hl7.org/fhir/StructureDefinition/Observation\n", "/spec/fhirConfig")]
    public void GivenExtensionWithSpecConfigOverride_WhenReading_ThenFatalInvalidValueAtTheKey(string specLines, string expectedPointer)
    {
        var yaml = ExtensionHeader.Replace("mappings:\n", specLines + "mappings:\n", StringComparison.Ordinal) + "- name: m\n  extension: add\n";

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, expectedPointer, 10, 3));
        issue.Message.ShouldContain("not supported on extensions in v0.1");
    }

    [Theory]
    [InlineData("  openEhrConfig:\n    archetype: openEHR-EHR-COMPOSITION.c.v1\n", "/spec/openEhrConfig")]
    [InlineData("  fhirConfig:\n    structureDefinition: http://hl7.org/fhir/StructureDefinition/Bundle\n", "/spec/fhirConfig")]
    public void GivenContextWithSpecConfig_WhenReading_ThenFatalInvalidValueAtTheKey(string specLines, string expectedPointer)
    {
        var context = MappingFiles.ContextFile("C", "OBSERVATION.o", ["OBSERVATION.o"]).Content
            .Replace("  version: R4\n", "  version: R4\n" + specLines, StringComparison.Ordinal);

        var issue = DocumentReading.Read(context).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, expectedPointer, 9, 3));
        issue.Message.ShouldContain("not supported on contexts");
    }

    [Fact]
    public void GivenModelWithSpecUnidirectional_WhenReading_ThenStillSupported()
    {
        var result = DocumentReading.Read(DocumentReading.ModelHeaderWithSpec("  unidirectional: fhir->openehr"));

        result.Issues.ShouldBeEmpty();
        result.Document.ShouldNotBeNull().Spec.Unidirectional.ShouldBe(MappingDirection.FhirToOpenEhr);
    }

    [Fact]
    public void GivenModelWithSpecExtends_WhenReading_ThenFatalInvalidValueAtExtends()
    {
        var issue = DocumentReading.Read(DocumentReading.ModelHeaderWithSpec("  extends: OBSERVATION.other.v1")).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/spec/extends", 9, 3));
    }

    [Fact]
    public void GivenContextWithSpecExtends_WhenReading_ThenFatalInvalidValueAtExtends()
    {
        var context = MappingFiles.ContextFile("C", "OBSERVATION.o", ["OBSERVATION.o"]).Content
            .Replace("  version: R4\n", "  version: R4\n  extends: OBSERVATION.o\n", StringComparison.Ordinal);

        var issue = DocumentReading.Read(context).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/spec/extends"));
    }

    [Theory]
    [InlineData("  extends: null\n")]
    [InlineData("  extends:\n")]
    public void GivenContextWithNullSpecExtends_WhenReading_ThenFatalInvalidValueAtExtends(string extendsLine)
    {
        var context = MappingFiles.ContextFile("C", "OBSERVATION.o", ["OBSERVATION.o"]).Content
            .Replace("  version: R4\n", "  version: R4\n" + extendsLine, StringComparison.Ordinal);

        var issue = DocumentReading.Read(context).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/spec/extends", 9));
    }

    [Fact]
    public void GivenModelWithNullSpecExtends_WhenReading_ThenRejectedAtExtends()
    {
        var result = DocumentReading.Read(DocumentReading.ModelHeaderWithSpec("  extends: null"));

        result.Document.ShouldBeNull();
        result.Issues.ShouldContain(issue => issue.Severity == FhirConnectIssueSeverity.Fatal && issue.Pointer == "/spec/extends");
    }

    [Fact]
    public void GivenNestedAppendToInAModel_WhenReading_ThenFatalInvalidValueAtTheKey()
    {
        var issue = DocumentReading.ReadModel("""
            - name: parent
              followedBy:
                mappings:
                  - name: child
                    appendTo: parent
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/followedBy/mappings/0/appendTo", 14));
    }

    [Fact]
    public void GivenTopLevelAppendToInAModel_WhenReading_ThenFatalInvalidValueAtTheKey()
    {
        var issue = DocumentReading.ReadModel("- name: m\n  appendTo: other\n").SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/appendTo"));
    }

    [Fact]
    public void GivenNestedAppendToInsideAnAppendedMapping_WhenReading_ThenFatalInvalidValueAtTheKey()
    {
        var issue = DocumentReading.Read(ExtensionHeader + """
            - name: appended
              extension: append
              appendTo: parent
              followedBy:
                mappings:
                  - name: more
                    appendTo: elsewhere
            """).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/followedBy/mappings/0/appendTo"));
    }

    [Theory]
    [InlineData("append")]
    [InlineData("overwrite")]
    public void GivenTopLevelAppendOrOverwriteMethodInAModel_WhenReading_ThenFatalInvalidValue(string method)
    {
        var issue = DocumentReading.ReadModel($"- name: m\n  extension: {method}\n").SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.InvalidValue, "/mappings/0/extension"));
    }

    [Fact]
    public void GivenLegacyAddMarkersInAModel_WhenReading_ThenToleratedWithAWarningOnlyWhenNested()
    {
        var result = DocumentReading.ReadModel("""
            - name: top
              extension: add
              followedBy:
                mappings:
                  - name: nested
                    extension: add
            """);

        var warning = result.Issues.ShouldHaveSingleItem();
        (warning.Severity, warning.Pointer).ShouldBe((FhirConnectIssueSeverity.Warning, "/mappings/0/followedBy/mappings/0/extension"));
        var mapping = result.Document.ShouldBeOfType<ModelDocument>().Mappings[0];
        (mapping.Extension, mapping.FollowedBy[0].Extension).ShouldBe((ExtensionMethod.Add, null));
    }
}
