// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public class LocalReferenceEmissionTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void GivenTwoContainedTargets_WhenOneIsWithheld_ThenALiteralCannotBeRedirectedToTheOther(bool withholdFirst, bool conflictingWrittenId)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "focus.reference", "#1");
        for (var i = 0; i < 2; i++)
        {
            var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
            writer.SetReference(_session.Resolve(writer, writer.Root, "hasMember", createNew: true), child).ShouldBeTrue();
            _session.Write(writer, child.Root, "status", "final");
            if ((i == 0) == withholdFirst)
            {
                if (conflictingWrittenId)
                {
                    _session.Write(writer, child.Root, "id", "1");
                }

                writer.SetPrimitive(_session.Resolve(writer, child.Root, "meta.security"), "TEST").ShouldBeFalse();
            }
        }

        var resource = writer.Build().ShouldNotBeNull();
        resource.ContainsKey("focus").ShouldBe(!withholdFirst && !conflictingWrittenId);
        ((string?)resource["contained"]![0]!["id"]).ShouldBe("1");
        ((string?)resource["hasMember"]![0]!["reference"]).ShouldBe("#1");
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(withholdFirst || conflictingWrittenId ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAReferenceInPrimitiveMetadata_WhenEmitting_ThenItsWholeValueIsCheckedInTheOwnersNamespace(bool prebuilt)
    {
        var metadata = JsonNode.Parse("""{"extension":[{"url":"urn:sample","valueReference":{"reference":"#missing","display":"sample display"}}]}""")!.AsObject();
        var bundle = new FhirBundleBuilder(_session.Issues);
        if (prebuilt)
        {
            bundle.AddEntry(new JsonObject { ["resourceType"] = "Observation", ["status"] = "final", ["_status"] = metadata }, WriterSession.Origin);
        }
        else
        {
            var writer = bundle.AddInlineEntry("Observation", WriterSession.Origin).ShouldNotBeNull();
            writer.SetValue(_session.Resolve(writer, writer.Root, "status"), "code", JsonValue.Create("final"), metadata).ShouldBeTrue();
        }

        bundle.AddEntry(JsonNode.Parse("""{"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"missing","active":true}],"subject":{"reference":"#missing"}}""")!.AsObject(), WriterSession.Origin);
        var entries = bundle.Build()["entry"]!.AsArray();
        entries[0]!["resource"]!["_status"].ShouldBeJson("""{"extension":[{"url":"urn:sample"}]}""");
        ((string?)entries[1]!["resource"]!["subject"]!["reference"]).ShouldBe("#missing");
        var issue = _session.SingleIssue();
        (issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueCodes.UnresolvedReference, "Observation._status.extension.valueReference.reference"));
        issue.Message.ShouldNotContain("missing");
        issue.Message.ShouldNotContain("sample display");
    }

    [Fact]
    public void GivenOnlyADanglingReferenceAndALiftedLabel_WhenEmitting_ThenNoOwnerIsManufactured()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "focus.reference", "#missing");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(_session.Resolve(writer, writer.Root, "hasMember"), child).ShouldBeTrue();
        _session.Write(writer, child.Root, "meta.security.code", "TEST");

        writer.Build().ShouldBeNull();
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.FhirSchema && i.Message.Contains("no container to protect"));
    }

    [Fact]
    public void GivenAChildWhoseOnlyContentIsADanglingReference_WhenEmitting_ThenItsIncomingReferenceIsAlsoRemoved()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, child.Root, "focus.reference", "#missing");
        var member = _session.Resolve(writer, writer.Root, "hasMember");
        _session.Write(writer, member, "display", "sample display");
        writer.SetReference(member, child).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.Count(i => i.Code == FhirConnectIssueCodes.UnresolvedReference).ShouldBe(2);
    }

    [Fact]
    public void GivenMetadataAddedToAnExistingPrimitive_WhenItsReferenceIsOmitted_ThenTheMetadataWriteIsReported()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var origin = new FhirWriteOrigin("metadata mapping", new Model.SourceLocation("metadata.yml", 7, 3), "metadata", "/source");
        var target = writer.Resolve(writer.Root, "status", false, origin).ShouldNotBeNull();
        var metadata = JsonNode.Parse("""{"extension":[{"url":"urn:sample","valueReference":{"reference":"#missing"}}]}""")!.AsObject();
        writer.SetValue(target, "code", JsonValue.Create("final"), metadata).ShouldBeTrue();

        writer.Build().ShouldNotBeNull();
        var issue = _session.SingleIssue();
        (issue.MappingName, issue.File, issue.Line, issue.Column, issue.OpenEhrPath).ShouldBe(("metadata", "metadata.yml", 7, 3, "/source"));
    }

    [Fact]
    public void GivenALinkInsideAnUnresolvedReference_WhenTheReferenceIsRemoved_ThenItsOrphanedContainedResourceIsNotReleased()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var focus = _session.Resolve(writer, writer.Root, "focus");
        _session.Write(writer, focus, "reference", "#missing");
        var child = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, child.Root, "status", "final");
        writer.SetReference(_session.Resolve(writer, focus, "extension.value.ofType(Reference)"), child).ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","status":"final"}""");
        _session.Issues.ShouldContain(i => i.Code == FhirConnectIssueCodes.UnresolvedReference);
    }
}
