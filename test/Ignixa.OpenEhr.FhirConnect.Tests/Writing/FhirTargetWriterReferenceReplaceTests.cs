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
        writer.Build()["code"].ShouldNotBeNull().ToJsonString().ShouldBe("""{"text":"Leukocytes"}""");
    }

    [Theory]
    [InlineData("Observation", "component", true)]
    [InlineData("Observation", "code", false)]
    [InlineData("Observation", "noSuchElement", false)]
    [InlineData("DiagnosticReport", "result", true)]
    public void GivenAResourceRoot_WhenAskingWhetherAnElementRepeats_ThenTheR4SchemaAnswers(string resourceType, string element, bool repeats)
    {
        var writer = _session.Create(resourceType);

        writer.Repeats(writer.Root, element).ShouldBe(repeats);
        _session.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void GivenAnUnresolvedChoiceOrAPrimitive_WhenAskingWhetherAnElementRepeats_ThenItDoesNot()
    {
        var writer = _session.Create("Observation");

        writer.Repeats(_session.Resolve(writer, writer.Root, "value"), "coding").ShouldBeFalse();
        writer.Repeats(_session.Resolve(writer, writer.Root, "status"), "id").ShouldBeFalse();
        writer.Repeats(_session.Resolve(writer, writer.Root, "value.ofType(CodeableConcept)"), "coding").ShouldBeTrue();
    }
}
