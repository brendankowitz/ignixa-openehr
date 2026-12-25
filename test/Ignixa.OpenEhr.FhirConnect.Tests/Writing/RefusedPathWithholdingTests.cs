// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>Every way <see cref="FhirTargetWriter.Resolve"/> refuses a path classifies the refusal by the same rule.</summary>
public sealed class RefusedPathWithholdingTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("component[0].code", FhirConnectIssueCodes.FhirPath, false)]
    [InlineData("code.first()", FhirConnectIssueCodes.FhirPath, true)]
    [InlineData("code.unknown", FhirConnectIssueCodes.FhirSchema, false)]
    [InlineData("contained", FhirConnectIssueCodes.FhirSchema, true)]
    public void GivenAPathRefusedByTheParserOrTheSchema_WhenResolving_ThenOnlyAnUnprovenTargetIsWithheld(string path, string code, bool withheld)
    {
        var writer = _session.Create("Observation");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        AssertRefused(writer, code, withheld);
    }

    [Theory]
    [InlineData("code", false)]
    [InlineData("", true)]
    public void GivenAnEmptyPathThatAsksForANewOccurrence_WhenResolving_ThenTheReceiverDecides(string receiver, bool withheld)
    {
        var writer = _session.Create("Observation");
        var target = _session.Resolve(writer, writer.Root, receiver);

        writer.Resolve(target, string.Empty, true, WriterSession.Origin).ShouldBeNull();

        AssertRefused(writer, FhirConnectIssueCodes.FhirPath, withheld);
    }

    [Theory]
    [InlineData("system", false)]
    [InlineData("system.first()", true)]
    public void GivenADiscardedReceiver_WhenResolving_ThenOnlyAnUnprovenTargetIsWithheld(string path, bool withheld)
    {
        var writer = _session.Create("DiagnosticReport");
        var encounter = _session.Resolve(writer, writer.Root, "encounter");
        _session.Write(writer, encounter, "identifier.value", "VN-1");
        var identifier = _session.Resolve(writer, encounter, "identifier");
        var contained = writer.CreateContained("Encounter", WriterSession.Origin).ShouldNotBeNull();
        writer.SetReference(encounter, contained, replaceContent: true).ShouldBeTrue();
        _session.Issues.Clear();

        writer.Resolve(identifier, path, false, WriterSession.Origin).ShouldBeNull();

        AssertRefused(writer, FhirConnectIssueCodes.FhirConflict, withheld);
    }

    private void AssertRefused(FhirTargetWriter writer, string code, bool withheld)
    {
        _session.Issues.Select(issue => issue.Code).ShouldBe(withheld ? [code, FhirConnectIssueCodes.ResourceWithheld] : [code]);
        (writer.Build() is null).ShouldBe(withheld);
    }
}
