// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

public sealed class RefusedObservationPathsTests
{
    private readonly WriterSession _session = new();

    [Theory]
    [InlineData("Observation.meta", FhirConnectIssueCodes.FhirSchema)]
    [InlineData("Observation.meta.security", FhirConnectIssueCodes.FhirSchema)]
    [InlineData("Observation.meta.bogus", FhirConnectIssueCodes.FhirSchema)]
    [InlineData("children().security", FhirConnectIssueCodes.FhirPath)]
    [InlineData("select(meta)", FhirConnectIssueCodes.FhirPath)]
    [InlineData("select(meta).security", FhirConnectIssueCodes.FhirPath)]
    [InlineData("%context.meta", FhirConnectIssueCodes.FhirPath)]
    [InlineData("%context.meta.security", FhirConnectIssueCodes.FhirPath)]
    [InlineData("#meta", FhirConnectIssueCodes.FhirPath)]
    [InlineData("#meta.security", FhirConnectIssueCodes.FhirPath)]
    [InlineData("contained.meta.security", FhirConnectIssueCodes.FhirSchema)]
    [InlineData(@"`m\u0065ta`.security", FhirConnectIssueCodes.FhirPath)]
    [InlineData("code | meta", FhirConnectIssueCodes.FhirPath)]
    [InlineData("iif(true, meta).security", FhirConnectIssueCodes.FhirPath)]
    [InlineData("repeat(meta).security", FhirConnectIssueCodes.FhirPath)]
    [InlineData("descendants().security", FhirConnectIssueCodes.FhirPath)]
    public void GivenAnUnprovenObservationPath_WhenRefused_ThenTheOriginalIssuePrecedesWithholding(string path, string refusal)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        writer.Build().ShouldBeNull();
        _session.Issues.Select(issue => issue.Code).ShouldBe([refusal, FhirConnectIssueCodes.ResourceWithheld]);
    }

    [Theory]
    [InlineData("code.unknown", FhirConnectIssueCodes.FhirSchema)]
    [InlineData("component[0].code", FhirConnectIssueCodes.FhirPath)]
    public void GivenAnOrdinaryObservationPath_WhenRefused_ThenTheResourceAndOriginalIssueRemain(string path, string refusal)
    {
        var writer = _session.Create("Observation");
        _session.Write(writer, writer.Root, "status", "final");

        writer.Resolve(writer.Root, path, false, WriterSession.Origin).ShouldBeNull();

        writer.Build().ShouldNotBeNull()["status"]!.GetValue<string>().ShouldBe("final");
        _session.SingleIssue().Code.ShouldBe(refusal);
    }
}
