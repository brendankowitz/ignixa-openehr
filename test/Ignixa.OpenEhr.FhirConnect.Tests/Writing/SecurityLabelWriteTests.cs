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
}
