// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// A writer link is an identity, a literal <c>reference</c> is text (F51 F-e). Content holding a link never equals an
/// imported literal, even one spelling the link's provisional placeholder or its final id.
/// </summary>
public class WriterLinkEqualityTests
{
    private static readonly FhirWriteOrigin LabelOrigin = new("label mapping", new Model.SourceLocation("labels.yml", 5, 9), "label", "/source/label");

    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("#contained-0", true)]
    [InlineData("#contained-0", false)]
    [InlineData("#1", true)]
    [InlineData("#1", false)]
    public void GivenALinkedReference_WhenALiteralIsMergedIntoIt_ThenTheMergeIsAConflict(string literal, bool wholeResource)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var patient = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, patient.Root, "active", "true");
        var subject = _session.Resolve(writer, writer.Root, "subject");
        writer.SetReference(subject, patient).ShouldBeTrue();

        var reference = new JsonObject { ["reference"] = literal };
        var merged = wholeResource
            ? writer.SetValue(writer.Root, "Observation", new JsonObject { ["subject"] = reference }, null)
            : writer.SetValue(subject, "Reference", reference, null);

        merged.ShouldBeFalse();
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"1","active":true}],"status":"final","subject":{"reference":"#1"}}
            """);
    }

    [Fact]
    public void GivenALinkInsideALabel_WhenALiteralSpellingItsPlaceholderIsMerged_ThenTheLabelWriteFailsAndTheOwnerIsWithheld()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var patient = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, patient.Root, "active", "true");
        writer.SetReference(_session.Resolve(writer, writer.Root, "subject"), patient).ShouldBeTrue();
        var label = writer.Resolve(writer.Root, "meta.security", false, LabelOrigin).ShouldNotBeNull();
        writer.SetPrimitive(writer.Resolve(label, "code", false, LabelOrigin).ShouldNotBeNull(), "R").ShouldBeTrue();
        var source = writer.Resolve(label, "extension.where(url='urn:test:source').value.ofType(Reference)", false, LabelOrigin).ShouldNotBeNull();
        writer.SetReference(source, patient).ShouldBeTrue();

        writer.SetValue(label, "Coding", JsonNode.Parse("""
            {"extension":[{"url":"urn:test:source","valueReference":{"reference":"#contained-0"}}],"code":"R"}
            """)!, null).ShouldBeFalse();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([FhirConnectIssueCodes.FhirConflict, FhirConnectIssueCodes.ResourceWithheld]);
        _session.Issues.ShouldAllBe(issue => issue.MappingName == "label" && issue.Line == 5 && !issue.Message.Contains("#contained-0"));
    }

    [Fact]
    public void GivenALinkInAReservedOccurrence_WhenAnEqualValueIsMergedAroundIt_ThenTheMergeSucceeds()
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");
        var patient = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, patient.Root, "active", "true");
        var label = writer.Resolve(writer.Root, "meta.security", false, LabelOrigin).ShouldNotBeNull();
        writer.SetPrimitive(writer.Resolve(label, "code", false, LabelOrigin).ShouldNotBeNull(), "R").ShouldBeTrue();
        var extension = writer.Resolve(label, "extension", true, LabelOrigin).ShouldNotBeNull();
        writer.SetPrimitive(writer.Resolve(extension, "url", false, LabelOrigin).ShouldNotBeNull(), "urn:test:source").ShouldBeTrue();
        writer.SetReference(writer.Resolve(extension, "value.ofType(Reference)", false, LabelOrigin).ShouldNotBeNull(), patient).ShouldBeTrue();

        // The merge comparator leaves a separately reserved occurrence out, so its link can neither contradict the import
        // nor be replaced by it: the reusable Coding already holds the imported code.
        writer.SetValue(writer.Resolve(writer.Root, "meta", false, LabelOrigin).ShouldNotBeNull(), "Meta",
            JsonNode.Parse("""{"security":[{"code":"R"}]}""")!, null).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","meta":{"security":[{"extension":[{"url":"urn:test:source","valueReference":{"reference":"#1"}}],"code":"R"}]},
             "contained":[{"resourceType":"Patient","id":"1","active":true}],"status":"final"}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenALinkedReference_WhenTheSameLinkIsSetAgain_ThenTheRepeatSucceeds()
    {
        var writer = _session.Create("Observation");
        var patient = writer.CreateContained("Patient", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, patient.Root, "active", "true");
        var subject = _session.Resolve(writer, writer.Root, "subject");
        writer.SetReference(subject, patient).ShouldBeTrue();
        writer.SetReference(subject, patient).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation","contained":[{"resourceType":"Patient","id":"1","active":true}],"subject":{"reference":"#1"}}
            """);
        _session.Issues.ShouldBeEmpty();
    }
}
