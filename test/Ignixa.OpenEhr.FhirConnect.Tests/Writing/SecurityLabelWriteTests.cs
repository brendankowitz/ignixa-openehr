// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Public writer API writes at a resource's security labels: a write that does not write its label fails closed.</summary>
public class SecurityLabelWriteTests
{
    private static readonly FhirWriteOrigin LabelOrigin = new("label mapping", new Model.SourceLocation("labels.yml", 11, 7), "label", "/source/label");

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("meta.where(security.code='R')", "Meta", "{}")]
    [InlineData("meta.where(security.code='R')", "Meta", """{"tag":[{}]}""")]
    [InlineData("meta.security", "Coding", "{}")]
    [InlineData("meta.security", "Coding", """{"extension":[{}]}""")]
    [InlineData("meta.security.where(code='R')", "Coding", "{}")]
    [InlineData("meta.security.extension.value.ofType(Reference)", "Reference", "{}")]
    public void GivenAnEmptyValue_WhenWrittenAtASecurityLabel_ThenTheWriteIsRefusedAndTheOwnerWithheld(string path, string fhirType, string json)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Resolve(writer.Root, path, false, LabelOrigin).ShouldNotBeNull();

        // F51 F-c, F55 F-k: the importer accepts an empty complex value as a no-op, which must not report a label
        // write as successful when no label was written.
        writer.SetValue(target, fhirType, JsonNode.Parse(json)!, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
        _session.Issues.ShouldAllBe(issue => issue.MappingName == "label" && issue.Line == 11 && issue.Column == 7
            && issue.OpenEhrPath == "/source/label" && issue.FhirPath == "Observation." + path);
    }

    [Theory]
    [InlineData("meta.where(security.code='R')", null)]
    [InlineData("meta.security", null)]
    [InlineData("meta", "{}")]
    public void GivenASecuritySelectorThatIsOnlyResolved_WhenBuilding_ThenNoLabelIsRequired(string path, string? json)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Resolve(writer.Root, path, false, LabelOrigin).ShouldNotBeNull();
        if (json is not null)
        {
            // Without a security selector an empty Meta is an ordinary no-op.
            writer.SetValue(target, "Meta", JsonNode.Parse(json)!, null).ShouldBeTrue();
        }

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAPlainMetaHandleSharingAPendingSecuritySelector_WhenAnEmptyMetaIsWritten_ThenItIsRefusedConservatively()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        writer.Resolve(writer.Root, "meta.where(security.code='R')", false, LabelOrigin).ShouldNotBeNull();

        // Both handles address one pending Meta, whose population would write the selected label.
        var meta = writer.Resolve(writer.Root, "meta", false, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(meta, "Meta", new JsonObject(), null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Theory]
    [InlineData("meta.security", "Coding", """{"code":"R"}""", "{}")]
    [InlineData("meta.security", "Coding", """{"code":"R"}""", """{"extension":[{}]}""")]
    [InlineData("meta.where(security.code='R')", "Meta", """{"versionId":"1"}""", "{}")]
    public void GivenAWrittenLabel_WhenAnEmptyValueIsWrittenThroughTheSameHandle_ThenTheWriteIsRefusedAndTheOwnerWithheld(string path, string fhirType, string first, string empty)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Resolve(writer.Root, path, false, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(target, fhirType, JsonNode.Parse(first)!, null).ShouldBeTrue();

        // The submitted value decides, not the target's earlier state: this write itself wrote nothing.
        writer.SetValue(target, fhirType, JsonNode.Parse(empty)!, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Theory]
    [InlineData("", "meta[0].security.code", true)]
    [InlineData("", "meta.first().security", true)]
    [InlineData("", "meta[0].tag", true)]
    [InlineData("meta", "[0].security", true)]
    [InlineData("", "code[0].text", false)]
    [InlineData("", "extension.value.ofType(Meta)[0].security", false)]
    public void GivenARefusedPublicTargetThatStopsParsingAtTheResourceMeta_WhenResolving_ThenTheOwnerIsWithheldConservatively(string parent, string path, bool withheld)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var start = parent.Length == 0 ? writer.Root : writer.Resolve(writer.Root, parent, false, LabelOrigin).ShouldNotBeNull();

        // Whether the unparsed rest named a label is unknown, and the grammar does not admit either spelling: a refused
        // write target at the resource's own Meta is a write failure, classified conservatively (p10, D6).
        writer.Resolve(start, path, false, LabelOrigin).ShouldBeNull();

        (writer.Build() is null).ShouldBe(withheld);
        _session.Issues.Select(issue => issue.Code).ShouldBe(withheld
            ? [FhirConnectIssueCodes.FhirPath, FhirConnectIssueCodes.ResourceWithheld]
            : [FhirConnectIssueCodes.FhirPath]);
        _session.Issues.ShouldAllBe(issue => issue.MappingName == "label" && issue.Line == 11);
    }

    [Fact]
    public void GivenAWrittenLabel_WhenTheSameCodingIsWrittenAgain_ThenTheRepeatSucceeds()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var label = writer.Resolve(writer.Root, "meta.security", false, LabelOrigin).ShouldNotBeNull();
        writer.SetValue(label, "Coding", JsonNode.Parse("""{"code":"R"}""")!, null).ShouldBeTrue();
        writer.SetValue(label, "Coding", JsonNode.Parse("""{"code":"R"}""")!, null).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","meta":{"security":[{"code":"R"}]},"status":"final"}""");
        _session.Issues.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"contained":[{"resourceType":"Patient","meta":{"security":[{"code":"R"}]}}]}""", false)]
    [InlineData("""{"contained":[{"resourceType":"Patient","active":true},{"resourceType":"Patient","meta":null}]}""", false)]
    [InlineData("""{"contained":[{"resourceType":"Patient","contained":[{"resourceType":"Patient","meta":{"security":[]}}]}]}""", false)]
    [InlineData("""{"contained":[{"resourceType":"Patient","meta":{"security":[{"code":"R"}]}}]}""", true)]
    public void GivenARefusedResourcePayload_WhenAContainedResourceInItMayCarryALabel_ThenTheOwnerIsWithheld(string payload, bool atContainedRoot)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var target = writer.Root;
        var type = "Observation";
        if (atContainedRoot)
        {
            var specimen = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
            writer.SetReference(_session.Resolve(writer, writer.Root, "specimen"), specimen).ShouldBeTrue();
            _session.Write(writer, specimen.Root, "status", "available");
            (target, type) = (writer.Resolve(specimen.Root, string.Empty, false, LabelOrigin).ShouldNotBeNull(), "Specimen");
        }
        else
        {
            target = writer.Resolve(writer.Root, string.Empty, false, LabelOrigin).ShouldNotBeNull();
        }

        // F55 F-k: a value cannot carry resources, so the payload is refused. A contained resource's label would have
        // been lifted to the owner, which therefore must not ship the data written before without it.
        writer.SetValue(target, type, JsonNode.Parse(payload)!, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirSchema, FhirConnectIssueCodes.ResourceWithheld]);
        _session.Issues[1].ShouldSatisfyAllConditions(
            issue => issue.MappingName.ShouldBe("label"),
            issue => issue.Line.ShouldBe(11),
            issue => issue.Message.ShouldNotContain("\"R\""));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(9, true)]
    public void GivenARefusedPayloadNestingUnlabelledContainedResources_WhenRefused_ThenOnlyNestingPastTheBoundWithholdsTheOwner(int levels, bool withheld)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var payload = new JsonObject { ["resourceType"] = "Patient", ["active"] = true };
        for (var level = 0; level < levels; level++)
        {
            payload = new JsonObject { ["resourceType"] = "Patient", ["contained"] = new JsonArray(payload) };
        }

        payload.Remove("resourceType");
        writer.SetValue(writer.Root, "Observation", payload, null).ShouldBeFalse();

        (writer.Build() is null).ShouldBe(withheld);
        _session.Issues.Any(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(withheld);
    }

    [Theory]
    [InlineData(256, false)]
    [InlineData(257, true)]
    public void GivenARefusedPayloadWithManyUnlabelledContainedResources_WhenRefused_ThenOnlyAnInspectionPastTheBudgetWithholdsTheOwner(int count, bool withheld)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var contained = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            contained.Add(new JsonObject { ["resourceType"] = "Patient", ["active"] = true });
        }

        writer.SetValue(writer.Root, "Observation", new JsonObject { ["contained"] = contained }, null).ShouldBeFalse();

        (writer.Build() is null).ShouldBe(withheld);
        _session.Issues.Any(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(withheld);
    }

    [Theory]
    [InlineData("Observation", """{"contained":[{"resourceType":"Patient","active":true}]}""", "fhir-schema")]
    [InlineData("Observation", """{"extension":[{"url":"urn:test","valueMeta":{"security":[{"code":"R"}]}}],"status":"amended"}""", "fhir-conflict")]
    [InlineData("Parameters", """{"parameter":[{"name":"p","resource":{"resourceType":"Patient","meta":{"security":[{"code":"R"}]}}}]}""", "fhir-schema")]
    public void GivenARefusedResourcePayload_WhenNoLabelInItAppliesToTheOwner_ThenOnlyTheWriteIsRefused(string resourceType, string payload, string code)
    {
        var writer = _session.Create(resourceType);
        var field = resourceType == "Parameters" ? "id" : "status";
        _session.Write(writer, writer.Root, field, "final");

        // A Meta inside a datatype extension is not resource metadata, and an embedded resource's label protects only
        // that resource, which is not written.
        writer.SetValue(writer.Root, resourceType, JsonNode.Parse(payload)!, null).ShouldBeFalse();

        ((string?)writer.Build().ShouldNotBeNull()[field]).ShouldBe("final");
        _session.SingleIssue().Code.ShouldBe(code);
    }
}
