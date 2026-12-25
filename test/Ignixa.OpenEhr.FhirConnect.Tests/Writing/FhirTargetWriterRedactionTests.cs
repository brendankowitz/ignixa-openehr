// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Writer issues name paths, expected shapes and conflict categories, never the values written (AGENTS.md: no patient data in diagnostics).</summary>
public class FhirTargetWriterRedactionTests
{
    private const string Secret = "SECRET";
    private const string SecretNumber = "987654321";

    private readonly WriterSession _session = new();

    [Fact]
    public void GivenRefusedWritesOfEveryKind_WhenReadingTheIssues_ThenNoMessageContainsAWrittenValue()
    {
        var writer = _session.Create("Observation");
        var status = _session.Resolve(writer, writer.Root, "status");
        var code = _session.Resolve(writer, writer.Root, "code");

        writer.SetPrimitive(status, Secret + "-A").ShouldBeTrue();
        writer.SetPrimitive(status, Secret + "-B").ShouldBeFalse();
        writer.SetValue(status, "code", JsonValue.Create(987654321), null).ShouldBeFalse();
        writer.SetValue(code, "CodeableConcept", JsonValue.Create(Secret + "-C"), null).ShouldBeFalse();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"text":"SECRET-D"}""")!, null).ShouldBeTrue();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"text":"SECRET-E"}""")!, null).ShouldBeFalse();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"SECRET-F":"x"}""")!, null).ShouldBeFalse();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"text":["SECRET-G"]}""")!, null).ShouldBeFalse();
        writer.SetValue(code, "CodeableConcept", JsonNode.Parse("""{"SECRET-H":null}""")!, null).ShouldBeFalse();
        var specimen = writer.CreateContained("Specimen", WriterSession.Origin).ShouldNotBeNull();
        var reference = _session.Resolve(writer, writer.Root, "specimen");
        writer.SetReference(reference, specimen).ShouldBeTrue();
        writer.SetPrimitive(_session.Resolve(writer, reference, "reference"), Secret + "-J").ShouldBeFalse();
        writer.Resolve(writer.Root, "code | SECRET-L", false, WriterSession.Origin).ShouldBeNull();
        var identifier = _session.Resolve(writer, writer.Root, "identifier.where(system='SECRET-M')");
        writer.SetPrimitive(_session.Resolve(writer, identifier, "system"), Secret + "-N").ShouldBeFalse();
        var patient = _session.Create("Patient");
        patient.SetPrimitive(_session.Resolve(patient, patient.Root, "active"), Secret + "-I").ShouldBeFalse();
        patient.Resolve(patient.Root, "communication.where(preferred='SECRET-K')", false, WriterSession.Origin).ShouldBeNull();

        // The path that does not parse also withholds its owner, with an issue of its own.
        _session.Issues.Count.ShouldBe(13);
        _session.Issues.Count(issue => issue.Code == FhirConnectIssueCodes.ResourceWithheld).ShouldBe(1);
        _session.Issues.ShouldAllBe(issue => !issue.Message.Contains(Secret, StringComparison.Ordinal) && !issue.Message.Contains(SecretNumber, StringComparison.Ordinal));
    }
}
