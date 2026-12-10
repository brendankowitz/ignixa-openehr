// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Primitive <c>_name</c> metadata: validated against the R4 Element definition, written in schema order, and kept on generated contained ids.</summary>
public class FhirPrimitiveElementTests
{
    private const string Extension = """{"extension":[{"url":"http://example.org/e","valueString":"v"}]}""";

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("""{"extension":"x"}""")]
    [InlineData("""{"id":5}""")]
    [InlineData("""{"extension":[{"url":"http://example.org/e","valueFoo":1}]}""")]
    [InlineData("""{"extension":[{"url":"http://example.org/e","valueInteger":4.5}]}""")]
    [InlineData("""{"value":"final"}""")]
    public void GivenPrimitiveElementThatDoesNotFitTheElementSchema_WhenSet_ThenSchemaIssueAndNothingWritten(string element)
    {
        var writer = _session.Create("Observation");

        writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", JsonValue.Create("final"), JsonNode.Parse(element)!.AsObject()).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        writer.Build().ShouldBeJson("""{"resourceType":"Observation"}""");
    }

    [Fact]
    public void GivenRepeatingPrimitiveWithInvalidMetadata_WhenMergedInAValue_ThenSchemaIssue()
    {
        var writer = _session.Create("Patient");

        writer.SetValue(
            _session.Resolve(writer, writer.Root, "name", createNew: true),
            "HumanName",
            JsonNode.Parse("""{"given":["Anna"],"_given":[{"extension":"x"}]}""")!,
            null).ShouldBeFalse();

        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
    }

    [Fact]
    public void GivenValidMetadataInAnyKeyOrder_WhenSet_ThenItIsWrittenInSchemaOrder()
    {
        var writer = _session.Create("Observation");
        var element = JsonNode.Parse("""{"extension":[{"valueString":"v","url":"http://example.org/e"}],"id":"s1"}""")!.AsObject();

        writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", JsonValue.Create("final"), element).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final","_status":{"id":"s1","extension":[{"url":"http://example.org/e","valueString":"v"}]}}""");
    }

    [Fact]
    public void GivenContainedWithAWrittenIdAndItsMetadata_WhenBuilding_ThenTheGeneratedIdKeepsTheMetadata()
    {
        var writer = _session.Create("Observation");
        var specimen = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        writer.SetValue(_session.Resolve(writer, specimen.Root, "id"), "id", JsonValue.Create("mine"), JsonNode.Parse(Extension)!.AsObject()).ShouldBeTrue();
        _session.Write(writer, specimen.Root, "identifier.value", "S1");
        writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), specimen).ShouldBeTrue();

        writer.Build().ShouldBeJson($$$"""
            {"resourceType":"Observation","contained":[{"resourceType":"Specimen","id":"1","_id":{{{Extension}}},"identifier":[{"value":"S1"}]}],
             "specimen":{"reference":"#1"}}
            """);
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
    }

    [Fact]
    public void GivenContainedWithExtensionOnlyIdMetadata_WhenBuilding_ThenTheMetadataSitsNextToTheGeneratedIdWithoutAnIssue()
    {
        var writer = _session.Create("Observation");
        var specimen = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        writer.SetValue(specimen.Root, "Specimen", JsonNode.Parse($$$"""{"identifier":[{"value":"S1"}],"_id":{{{Extension}}}}""")!, null).ShouldBeTrue();
        writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), specimen).ShouldBeTrue();

        writer.Build().ShouldBeJson($$$"""
            {"resourceType":"Observation","contained":[{"resourceType":"Specimen","id":"1","_id":{{{Extension}}},"identifier":[{"value":"S1"}]}],
             "specimen":{"reference":"#1"}}
            """);
        _session.Issues.ShouldBeEmpty();
    }
}
