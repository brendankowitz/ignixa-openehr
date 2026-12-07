// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>A <c>mappings:</c> key with no items (YAML null) is read as an empty list, with a warning.</summary>
public class NullMappingsTests
{
    [Fact]
    public void GivenModelWithNullMappings_WhenReading_ThenAcceptedWithEmptyMappingsAndWarningAtTheKey()
    {
        var result = DocumentReading.Read(DocumentReading.ModelHeader + "\nmappings:\n# nothing mapped yet\n");

        result.Document.ShouldBeOfType<ModelDocument>().Mappings.ShouldBeEmpty();
        var issue = result.Issues.ShouldHaveSingleItem();
        (issue.Severity, issue.Code, issue.Pointer, issue.Line, issue.Column)
            .ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.Normalized, "/mappings", 9, 1));
    }

    [Fact]
    public void GivenModelWithExplicitNullMappings_WhenReading_ThenAcceptedWithWarning()
    {
        var result = DocumentReading.Read(DocumentReading.ModelHeader + "\nmappings: null\n");

        result.Document.ShouldBeOfType<ModelDocument>().Mappings.ShouldBeEmpty();
        result.Issues.ShouldHaveSingleItem().Code.ShouldBe(FhirConnectIssueCodes.Normalized);
    }

    [Fact]
    public void GivenModelWithMappingsOfWrongType_WhenReading_ThenStillASchemaError()
    {
        var issue = DocumentReading.Read(DocumentReading.ModelHeader + "\nmappings: none\n").SingleIssue();

        (issue.Code, issue.Pointer).ShouldBe((FhirConnectIssueCodes.Schema, "/mappings"));
    }

    [Theory]
    [InlineData("model/cluster/org.highmed/lebensphase.v0.yml")]
    [InlineData("model/cluster/org.highmed/study_details.v1.yml")]
    public void GivenVendoredModelWithEmptyMappingsKey_WhenReading_ThenAcceptedWithOneWarning(string path)
    {
        var content = File.ReadAllText(RepoRoot.Combine("vendor/fhirconnect-mapping-lib/" + path));

        var result = DocumentReading.Read(content);

        result.Document.ShouldBeOfType<ModelDocument>().Mappings.ShouldBeEmpty();
        result.Issues.ShouldHaveSingleItem().Severity.ShouldBe(FhirConnectIssueSeverity.Warning);
    }
}
