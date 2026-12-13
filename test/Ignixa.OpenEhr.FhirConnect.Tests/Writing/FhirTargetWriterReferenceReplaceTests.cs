// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// A <c>reference</c> mapping supersedes what an earlier mapping wrote into the same Reference (an identifier-only
/// Reference replaced by a resolved one), as openFHIR does (core FhirInstanceCreator.java:275-301 at 554a83b5). The engine
/// asks for it explicitly; the default keeps the Reference's other content.
/// </summary>
public class FhirTargetWriterReferenceReplaceTests
{
    private readonly WriterSession _session = new();

    [Fact]
    public void GivenAReplacedReference_WhenSelectingItsDiscardedIdentifier_ThenANewReferenceIsWritten()
    {
        const string Path = "result.where(identifier.value='old')";
        var writer = _session.Create("DiagnosticReport");
        var result = _session.Resolve(writer, writer.Root, Path);
        _session.Write(writer, result, "display", "before");
        var contained = writer.CreateContained("Observation", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, contained.Root, "status", "final");
        writer.SetReference(result, contained, replaceContent: true).ShouldBeTrue();

        _session.Write(writer, writer.Root, Path + ".display", "after");

        writer.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport","contained":[{"resourceType":"Observation","id":"1","status":"final"}],
             "result":[{"reference":"#1"},{"identifier":{"value":"old"},"display":"after"}]}
            """);
        _session.SingleIssue().Code.ShouldBe(FhirConnectIssueCodes.FhirConflict);
    }

    [Fact]
    public void GivenHandlesIntoContentAReplacementDiscarded_WhenWritingThroughThem_ThenEveryWriteIsRefusedWithAConflictAndNothingIsLost()
    {
        var writer = _session.Create("DiagnosticReport");
        var encounter = _session.Resolve(writer, writer.Root, "encounter");
        var populated = _session.Resolve(writer, encounter, "identifier.value");
        writer.SetPrimitive(populated, "VN-1").ShouldBeTrue();
        var identifier = _session.Resolve(writer, encounter, "identifier");
        var pendingDisplay = _session.Resolve(writer, encounter, "display");
        var contained = writer.CreateContained("Encounter", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, contained.Root, "identifier.value", "MII_0000001");
        writer.SetReference(encounter, contained, replaceContent: true).ShouldBeTrue();
        _session.Issues.Clear();

        writer.SetPrimitive(populated, "VN-1").ShouldBeFalse();
        writer.SetPrimitive(pendingDisplay, "stale").ShouldBeFalse();
        writer.Resolve(identifier, "system", createNewOccurrence: false, WriterSession.Origin).ShouldBeNull();
        writer.SetValue(identifier, "Identifier", new System.Text.Json.Nodes.JsonObject { ["value"] = "stale" }, null).ShouldBeFalse();

        _session.Issues.Select(issue => (issue.Code, issue.FhirPath)).ShouldBe(
        [
            (FhirConnectIssueCodes.FhirConflict, "DiagnosticReport.encounter.identifier.value"),
            (FhirConnectIssueCodes.FhirConflict, "DiagnosticReport.encounter.display"),
            (FhirConnectIssueCodes.FhirConflict, "DiagnosticReport.encounter.identifier.system"),
            (FhirConnectIssueCodes.FhirConflict, "DiagnosticReport.encounter.identifier"),
        ]);
        _session.Issues.ShouldAllBe(issue => issue.Message.Contains("discarded"));
        writer.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport",
             "contained":[{"resourceType":"Encounter","id":"1","identifier":[{"value":"MII_0000001"}]}],
             "encounter":{"reference":"#1"}}
            """);
    }

    [Fact]
    public void GivenAReplacementTheWriterRefused_WhenWritingThroughTheHandlesItWouldHaveDiscarded_ThenTheyStillWork()
    {
        var writer = _session.Create("Observation");
        var specimen = _session.Resolve(writer, writer.Root, "specimen");
        var identifier = _session.Resolve(writer, specimen, "identifier.value");
        writer.SetPrimitive(identifier, "BP-1").ShouldBeTrue();
        var contained = writer.CreateContained("Encounter", WriterSession.Origin).ShouldNotBeNull();

        writer.SetReference(specimen, contained, replaceContent: true).ShouldBeFalse();
        writer.SetPrimitive(_session.Resolve(writer, specimen, "display"), "kept").ShouldBeTrue();

        writer.Build().ShouldBeJson("""{"resourceType":"Observation","specimen":{"identifier":{"value":"BP-1"},"display":"kept"}}""");
    }

    [Fact]
    public void GivenAReferenceHoldingAnIdentifier_WhenReplacingItWithAContainedReference_ThenOnlyTheLocalReferenceRemainsAndTheDiscardIsReported()
    {
        var writer = _session.Create("DiagnosticReport");
        var encounter = _session.Resolve(writer, writer.Root, "encounter");
        _session.Write(writer, encounter, "identifier.type.coding.code", "VN");
        var contained = writer.CreateContained("Encounter", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, contained.Root, "identifier.value", "MII_0000001");

        writer.SetReference(encounter, contained, replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"DiagnosticReport",
             "contained":[{"resourceType":"Encounter","id":"1","identifier":[{"value":"MII_0000001"}]}],
             "encounter":{"reference":"#1"}}
            """);
        var issue = _session.SingleIssue();
        (issue.Severity, issue.Code, issue.FhirPath).ShouldBe((FhirConnectIssueSeverity.Warning, FhirConnectIssueCodes.FhirConflict, "DiagnosticReport.encounter"));
        issue.Message.ShouldContain("replaces");
    }

    [Fact]
    public void GivenAnEmptyReference_WhenReplacingIt_ThenTheReferenceIsWrittenWithoutAnIssue()
    {
        var writer = _session.Create("Observation");
        var specimen = _session.Resolve(writer, writer.Root, "specimen");
        var contained = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, contained.Root, "identifier.value", "BP_000001");

        writer.SetReference(specimen, contained, replaceContent: true).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation",
             "contained":[{"resourceType":"Specimen","id":"1","identifier":[{"value":"BP_000001"}]}],
             "specimen":{"reference":"#1"}}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAReferenceHoldingAnIdentifier_WhenSettingTheReferenceWithoutReplacing_ThenTheIdentifierIsKept()
    {
        var writer = _session.Create("Observation");
        var specimen = _session.Resolve(writer, writer.Root, "specimen");
        _session.Write(writer, specimen, "identifier.value", "BP_000001");
        var contained = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, contained.Root, "identifier.value", "BP_000001");

        writer.SetReference(specimen, contained).ShouldBeTrue();

        writer.Build().ShouldBeJson("""
            {"resourceType":"Observation",
             "contained":[{"resourceType":"Specimen","id":"1","identifier":[{"value":"BP_000001"}]}],
             "specimen":{"reference":"#1","identifier":{"value":"BP_000001"}}}
            """);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenATargetThatCannotHoldAReference_WhenReplacing_ThenTheWriteIsRefusedAndItsContentIsKept()
    {
        var writer = _session.Create("Observation");
        var code = _session.Resolve(writer, writer.Root, "code");
        _session.Write(writer, code, "text", "Leukocytes");
        var contained = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        _session.Write(writer, contained.Root, "identifier.value", "BP_000001");

        writer.SetReference(code, contained, replaceContent: true).ShouldBeFalse();

        _session.Issues[0].Code.ShouldBe(FhirConnectIssueCodes.FhirSchema);
        writer.Build().ShouldNotBeNull()["code"].ShouldNotBeNull().ToJsonString().ShouldBe("""{"text":"Leukocytes"}""");
    }

    [Theory]
    [InlineData("Observation", "component", true)]
    [InlineData("Observation", "code", false)]
    [InlineData("Observation", "noSuchElement", false)]
    [InlineData("DiagnosticReport", "result", true)]
    public void GivenAResourceRoot_WhenAskingWhetherAnElementRepeats_ThenTheR4SchemaAnswers(string resourceType, string element, bool repeats)
    {
        var writer = _session.Create(resourceType);

        (writer.ChildElement(writer.Root, element) is { IsCollection: true }).ShouldBe(repeats);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnUnresolvedChoiceOrAPrimitive_WhenAskingWhetherAnElementRepeats_ThenItDoesNot()
    {
        var writer = _session.Create("Observation");

        writer.ChildElement(_session.Resolve(writer, writer.Root, "value"), "coding").ShouldBeNull();
        writer.ChildElement(_session.Resolve(writer, writer.Root, "status"), "id").ShouldBeNull();
        writer.ChildElement(_session.Resolve(writer, writer.Root, "value.ofType(CodeableConcept)"), "coding").ShouldNotBeNull().IsCollection.ShouldBeTrue();
    }
}
