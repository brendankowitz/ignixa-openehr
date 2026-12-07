// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// The shape an extension file must have for its methods to be applied: checked when the file is read, so a
/// malformed extension is rejected once as a file rather than once per context that uses it.
/// </summary>
public class ExtensionDocumentTests
{
    private static readonly string ExtensionHeader = Header();

    [Fact]
    public void GivenWellFormedExtension_WhenReading_ThenAcceptedWithMethods()
    {
        var result = DocumentReading.Read(ExtensionHeader + """
            - name: added
              extension: add
              with:
                fhir: $resource.id
            - name: appended
              extension: append
              appendTo: parent.child
              followedBy:
                mappings:
                  - name: more
            - name: target
              extension: overwrite
              with:
                fhir: $resource.code
            """);

        result.Issues.ShouldBeEmpty();
        var document = result.Document.ShouldBeOfType<ModelDocument>();
        document.Kind.ShouldBe(FhirConnectDocumentKind.Extension);
        document.Mappings.Select(m => (m.Extension, m.AppendTo)).ShouldBe(
            [(ExtensionMethod.Add, null), (ExtensionMethod.Append, "parent.child"), (ExtensionMethod.Overwrite, null)]);
    }

    [Fact]
    public void GivenExtensionWithoutExtends_WhenReading_ThenFatalMissingKeyAtSpec()
    {
        var issue = DocumentReading.Read(Header(extends: false) + "- name: added\n  extension: add\n").SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.MissingKey, "/spec", 6));
    }

    [Fact]
    public void GivenTopLevelExtensionMappingWithoutMethod_WhenReading_ThenFatalExtensionMergeAtTheMapping()
    {
        var issue = DocumentReading.Read(ExtensionHeader + """
            - name: unmarked
              with:
                fhir: $resource.id
            """).SingleIssue();

        (issue.Code, issue.Pointer, issue.Line, issue.Column).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, "/mappings/0", 11, 3));
        issue.Message.ShouldContain("unmarked");
    }

    [Fact]
    public void GivenAppendWithoutAppendTo_WhenReading_ThenFatalExtensionMerge()
    {
        var issue = DocumentReading.Read(ExtensionHeader + """
            - name: appended
              extension: append
              followedBy:
                mappings:
                  - name: more
            """).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, "/mappings/0"));
        issue.Message.ShouldContain("appendTo");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  followedBy:\n    mappings: []\n")]
    public void GivenAppendWithoutFollowedByMappings_WhenReading_ThenFatalExtensionMerge(string followedBy)
    {
        var issue = DocumentReading.Read(ExtensionHeader + "- name: appended\n  extension: append\n  appendTo: parent\n" + followedBy).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, "/mappings/0"));
        issue.Message.ShouldContain("followedBy");
    }

    [Theory]
    [InlineData("with:\n    fhir: $resource", "with")]
    [InlineData("slotArchetype: CLUSTER.x.v1", "slotArchetype")]
    [InlineData("fhirCondition:\n    targetRoot: $resource\n    operator: empty", "fhirCondition")]
    public void GivenAppendWithAnotherKey_WhenReading_ThenFatalExtensionMergeAtThatKey(string extra, string key)
    {
        var issue = DocumentReading.Read(ExtensionHeader + $"- name: appended\n  extension: append\n  appendTo: parent\n  {extra}\n"
            + "  followedBy:\n    mappings:\n      - name: more\n").SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, "/mappings/0/" + key, 14));
    }

    [Theory]
    [InlineData("add")]
    [InlineData("overwrite")]
    public void GivenAppendToWithoutAppendMethod_WhenReading_ThenFatalExtensionMergeAtAppendTo(string method)
    {
        var issue = DocumentReading.Read(ExtensionHeader + $"- name: m\n  extension: {method}\n  appendTo: parent\n").SingleIssue();

        (issue.Code, issue.Pointer, issue.Line).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, "/mappings/0/appendTo", 13));
    }

    [Fact]
    public void GivenExtensionWithPreprocessor_WhenReading_ThenFatalExtensionMergeAtThePreprocessor()
    {
        var yaml = Header(preprocessor: "preprocessor:\n  fhirCondition:\n    targetRoot: $resource\n    operator: empty\n") + "- name: m\n  extension: add\n";

        var issue = DocumentReading.Read(yaml).SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.ExtensionMerge, "/preprocessor"));
    }

    [Fact]
    public void GivenModelWithUnmarkedMappings_WhenReading_ThenExtensionRulesDoNotApply()
    {
        var result = DocumentReading.ReadModel("""
              - name: plain
                with:
                  fhir: $resource.id
            """);

        result.Issues.ShouldBeEmpty();
    }

    /// <summary>The header of an extension file, ending with the <c>mappings:</c> line (line 10 when every part is present).</summary>
    private static string Header(bool extends = true, string preprocessor = "") =>
        "grammar: FHIRConnect/v1.0.0\ntype: extension\nmetadata:\n  name: EXT.test\n  version: 1.0.0\n"
        + "spec:\n  system: FHIR\n  version: R4\n"
        + (extends ? "  extends: OBSERVATION.test.v1\n" : string.Empty)
        + preprocessor
        + "mappings:\n";
}
