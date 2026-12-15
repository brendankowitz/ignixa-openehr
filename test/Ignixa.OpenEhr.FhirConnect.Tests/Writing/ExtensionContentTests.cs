// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class ExtensionContentTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenARealExtensionOnAPrimitiveLabelValue_WhenBuilding_ThenTheCompleteLabelSurvives(bool supplied)
    {
        const string Label = """{"extension":[{"url":"urn:outer","_valueString":{"extension":[{"url":"urn:inner","valueBoolean":false}]}}]}""";
        var builder = new FhirBundleBuilder(_session.Issues);
        if (supplied)
        {
            builder.AddEntry(JsonNode.Parse($$"""{"resourceType":"Observation","meta":{"security":[{{Label}}]},"status":"final"}""")!.AsObject(), WriterSession.Origin);
        }
        else
        {
            var writer = builder.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
            _session.Write(writer, writer.Root, "status", "final");
            writer.SetValue(_session.Resolve(writer, writer.Root, "meta.security"), "Coding", JsonNode.Parse(Label)!, null).ShouldBeTrue();
        }

        builder.Build()["entry"]![0]!["resource"]!["meta"]!["security"]![0].ShouldBeJson(Label);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAWrittenPrimitiveExtensionValue_WhenAnEmptyConstantIsRefused_ThenThePriorValueSurvives()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "extension.url", "urn:sample");
        var target = _session.Resolve(writer, writer.Root, "extension.value.ofType(string)");
        writer.SetPrimitive(target, "note").ShouldBeTrue();

        writer.SetPrimitive(target, "").ShouldBeFalse();

        writer.Build()!["extension"]![0].ShouldBeJson("""{"url":"urn:sample","valueString":"note"}""");
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
    }

    [Fact]
    public void GivenAnIncrementalLabelWithOnlyAnExtensionUrl_WhenBuilding_ThenThePopulatedOwnerIsWithheld()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        _session.Write(writer, writer.Root, "meta.security.code", "R");
        _session.Write(writer, writer.Root, "meta.security.extension.url", "urn:sample");

        writer.Build().ShouldBeNull();
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld && i.Line == 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnIncrementalExtensionWithBothBodies_WhenBuilding_ThenItIsOmittedAndALabelWithholdsTheOwner(bool atLabel)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var parent = atLabel ? "meta.security.extension" : "extension";
        if (atLabel)
        {
            _session.Write(writer, writer.Root, "meta.security.code", "R");
        }

        _session.Write(writer, writer.Root, parent + ".url", "urn:sample");
        _session.Write(writer, writer.Root, parent + ".value.ofType(string)", "v");
        _session.Write(writer, writer.Root, parent + ".extension.url", "urn:sample:child");
        _session.Write(writer, writer.Root, parent + ".extension.value.ofType(string)", "x");

        var built = writer.Build();

        if (atLabel)
        {
            built.ShouldBeNull();
            _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.ResourceWithheld);
        }
        else
        {
            built.ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        }

        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.IncompleteExtension && !i.Message.Contains("urn:sample"));
    }

    [Theory]
    [InlineData("""{"url":"urn:sample"}""")]
    [InlineData("""{"id":"marker","url":"urn:sample","valueCoding":{}}""")]
    [InlineData("""{"url":"urn:sample","extension":[{}]}""")]
    [InlineData("""{"url":"urn:sample","valueString":"v","extension":[{"url":"urn:sample:child","valueString":"x"}]}""")]
    public void GivenAnIncompleteExtension_WhenWritingTheWholeValue_ThenItIsRefusedBeforeMerging(string json)
    {
        var writer = _session.Create("Observation");
        var extension = _session.Resolve(writer, writer.Root, "modifierExtension");
        _session.Write(writer, writer.Root, "status", "final");

        writer.SetValue(extension, "Extension", JsonNode.Parse(json)!, null).ShouldBeFalse();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirSchema, "Observation.modifierExtension", 3));
        issue.Message.ShouldNotContain("urn:sample");
    }

    [Theory]
    [InlineData("""{"extension":[{"url":"urn:sample","_valueString":{"extension":[]}}]}""")]
    [InlineData("""{"_status":{"extension":[{"url":"urn:sample","valueCodeableConcept":{}}]}}""")]
    [InlineData("""{"meta":{"security":[{"extension":[{"url":"urn:sample"}]}]}}""")]
    [InlineData("""{"extension":{"url":"urn:sample","valueReference":{"reference":"#absent"}}}""")]
    [InlineData("""{"extension":[[{"url":"urn:sample"}]]}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","_valueString":{"extension":[null]}}]}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","_valueString":"not an Element"}]}""")]
    [InlineData("""{"meta":{"security":[{"code":"R","extension":[{"url":"urn:sample","extension":[{"url":"urn:sample:inner"}]}]}]}}""")]
    [InlineData("""{"meta":{"security":[{"code":"R","extension":[{}]}]}}""")]
    [InlineData("""{"id":"a","_id":{"id":"marker","extension":[{}]}}""")]
    [InlineData("""{"id":"a","_id":{"extension":[{"url":"urn:sample","valueString":"v"},{"url":"urn:sample"}]}}""")]
    [InlineData("""{"meta":{"versionId":"1","_versionId":{"id":"marker","extension":[{}]}}}""")]
    [InlineData("""{"contained":[{"resourceType":"Patient","id":"c","_id":{"id":"marker","extension":[{"url":"urn:sample"}]}}]}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","valueString":"v","extension":[{"url":"urn:sample:child","valueString":"x"}]}]}""")]
    [InlineData("""{"meta":{"security":[{"code":"R","extension":[{"url":"urn:sample","valueString":"v","extension":[{"url":"urn:sample:child","valueString":"x"}]}]}]}}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","extension":[{"url":"urn:sample:child","valueString":"x","extension":[{"url":"urn:sample:leaf","valueBoolean":true}]}]}]}""")]
    [InlineData("""{"meta":{"security":[{"code":"R","extension":[{"url":"urn:sample","valueString":"","extension":[{"url":"urn:sample:child","valueString":"x"}]}]}]}}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","valueString":"v","extension":[]}]}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","valueString":"v","valueBoolean":true}]}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","valueBoolean":"true"}]}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","valueInteger":"1"}]}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","valueDate":"2024-13-01"}]}""")]
    [InlineData("""{"meta":{"security":[{"code":"R","extension":[{"url":"urn:sample","valueBoolean":"true"}]}]}}""")]
    [InlineData("""{"extension":[{"url":"urn:sample","valueCoding":{},"extension":[{"url":"urn:sample:child","valueString":"x"}]}]}""")]
    public void GivenASuppliedEntryWithAnIncompleteExtension_WhenBuilding_ThenOnlyThatEntryIsRefused(string fields)
    {
        var builder = new FhirBundleBuilder(_session.Issues);
        var entry = JsonNode.Parse(fields)!.AsObject();
        entry["resourceType"] = "Observation";
        entry["status"] = "final";
        builder.AddEntry(entry, WriterSession.Origin);
        builder.AddEntry(JsonNode.Parse("""{"resourceType":"Patient","active":true}""")!.AsObject(), WriterSession.Origin);

        builder.Build()["entry"]!.AsArray().ShouldHaveSingleItem()!["resource"].ShouldBeJson("""{"resourceType":"Patient","active":true}""");
        _session.Issues.ShouldNotBeEmpty();
        _session.Issues.ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.FhirSchema && issue.File == "test.yml"
            && issue.Line == 3 && issue.Column == 5 && !string.IsNullOrEmpty(issue.FhirPath) && !issue.Message.Contains("urn:sample"));
    }
}
