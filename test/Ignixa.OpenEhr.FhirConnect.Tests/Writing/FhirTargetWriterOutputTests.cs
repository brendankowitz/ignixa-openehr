// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Resource creation, deterministic output order, serialization through Ignixa, and the writer's lifecycle guards.</summary>
public class FhirTargetWriterOutputTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("Foo")]
    [InlineData("Resource")]
    [InlineData("DomainResource")]
    [InlineData("CodeableConcept")]
    [InlineData("Observation.component")]
    [InlineData("observation")]
    public void GivenUnknownOrAbstractResourceType_WhenCreating_ThenFatalSchemaIssueAndNoWriter(string resourceType)
    {
        FhirTargetWriter.CreateResource(resourceType, WriterSession.Origin, _session.Issues).ShouldBeNull();

        // The caller's type text is not a known FHIR name, so neither the path nor the message repeats it.
        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath, issue.File, issue.Line).ShouldBe((FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.FhirSchema, "Resource.resourceType", "test.yml", 3));
        issue.Message.ShouldNotContain(resourceType, Case.Sensitive);
    }

    [Theory]
    [InlineData("Secret<b>text")]
    [InlineData("CodeableConcept")]
    public void GivenAnUnknownContainedResourceType_WhenCreating_ThenTheIssueIsPositionedAtTheOwnerWithoutTheText(string resourceType)
    {
        var writer = _session.Create("Observation");

        writer.CreateContained(resourceType, WriterSession.Origin).ShouldBeNull();

        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath, issue.Line).ShouldBe((FhirConnectIssueCodes.FhirSchema, "Observation.contained", 3));
        issue.Message.ShouldNotContain(resourceType, Case.Sensitive);
    }

    [Fact]
    public void GivenWritesInReverseSchemaOrder_WhenBuilding_ThenResourceTypeIdMetaThenSchemaOrderWithChoiceAndUnderscoreInPlace()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "component.code.text", "systolic");
        _session.Write(writer, writer.Root, "interpretation.text", "high");
        _session.Write(writer, writer.Root, "value.ofType(Quantity).value", "120");
        _session.Write(writer, writer.Root, "effective.ofType(dateTime)", "2024-01-01");
        _session.Write(writer, writer.Root, "code.text", "BP");
        writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", JsonValue.Create("final"), new JsonObject { ["id"] = "s" }).ShouldBeTrue();
        _session.Write(writer, writer.Root, "extension.url", "http://example.org/e");
        _session.Write(writer, writer.Root, "extension.value.ofType(boolean)", "false");
        _session.Write(writer, writer.Root, "meta.profile", "http://example.org/p");
        _session.Write(writer, writer.Root, "id", "obs-1");

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","id":"obs-1","meta":{"profile":["http://example.org/p"]},
             "extension":[{"url":"http://example.org/e","valueBoolean":false}],
             "status":"final","_status":{"id":"s"},"code":{"text":"BP"},"effectiveDateTime":"2024-01-01",
             "valueQuantity":{"value":120},"interpretation":[{"text":"high"}],"component":[{"code":{"text":"systolic"}}]}
            """);
    }

    [Fact]
    public void GivenBuiltResource_WhenSerializingThroughIgnixa_ThenTheJsonTextKeepsTheBuiltOrder()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "value.ofType(Quantity).value", "120.0");
        _session.Write(writer, writer.Root, "status", "final");
        var resource = writer.Build().ShouldNotBeNull();

        FhirJson.ToJson(resource).ShouldBe("""{"resourceType":"Observation","status":"final","valueQuantity":{"value":120.0}}""");
        FhirJson.ToJson(resource, pretty: true).ReplaceLineEndings("\n").ShouldBe("""
            {
              "resourceType": "Observation",
              "status": "final",
              "valueQuantity": {
                "value": 120.0
              }
            }
            """.ReplaceLineEndings("\n"));
        resource.ShouldBeJson("""{"resourceType":"Observation","status":"final","valueQuantity":{"value":120.0}}""");
    }

    [Fact]
    public void GivenBuiltWriter_WhenUsedAgain_ThenInvalidOperation()
    {
        var writer = _session.Create("Observation");
        var status = _session.Resolve(writer, writer.Root, "status");
        writer.Build();

        Should.Throw<InvalidOperationException>(() => writer.Build());
        Should.Throw<InvalidOperationException>(() => writer.SetPrimitive(status, "final"));
        Should.Throw<InvalidOperationException>(() => writer.Resolve(writer.Root, "code", false, WriterSession.Origin));
    }

    [Fact]
    public void GivenHandleOfAnotherWriter_WhenUsed_ThenArgumentException()
    {
        var writer = _session.Create("Observation");
        var other = _session.Create("Observation");

        Should.Throw<ArgumentException>(() => writer.Resolve(other.Root, "status", false, WriterSession.Origin));
        Should.Throw<ArgumentException>(() => writer.SetPrimitive(other.Root, "x"));
        Should.Throw<ArgumentException>(() => writer.ElementTypes(other.Root));
    }

    [Fact]
    public void GivenNullArguments_WhenCalling_ThenArgumentNullException()
    {
        var writer = _session.Create("Observation");

        Should.Throw<ArgumentNullException>(() => FhirTargetWriter.CreateResource(null!, WriterSession.Origin, _session.Issues));
        Should.Throw<ArgumentNullException>(() => FhirTargetWriter.CreateResource("Observation", null!, _session.Issues));
        Should.Throw<ArgumentNullException>(() => FhirTargetWriter.CreateResource("Observation", WriterSession.Origin, null!));
        Should.Throw<ArgumentNullException>(() => writer.Resolve(null!, "status", false, WriterSession.Origin));
        Should.Throw<ArgumentNullException>(() => writer.Resolve(writer.Root, null!, false, WriterSession.Origin));
        Should.Throw<ArgumentNullException>(() => writer.Resolve(writer.Root, "status", false, null!));
        Should.Throw<ArgumentNullException>(() => writer.SetValue(writer.Root, null!, JsonValue.Create(1), null));
        Should.Throw<ArgumentNullException>(() => writer.SetValue(writer.Root, "code", null!, null));
        Should.Throw<ArgumentNullException>(() => writer.SetPrimitive(writer.Root, null!));
        Should.Throw<ArgumentNullException>(() => FhirJson.ToJson(null!));
    }
}
