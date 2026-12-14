// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.Rm;
using Xunit.Abstractions;
using static Ignixa.OpenEhr.FhirConnect.Tests.Engine.PlanFixture;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// What the plan holds for dropped members until the build (review round 3): compact records under a conversion-wide
/// allowance, not a full path per drop. The test gates on deterministic counts only: the record nodes kept
/// (<see cref="OpenEhrWritePlan.RetainedDropNodes"/>) and the absolute paths built
/// (<see cref="OpenEhrWritePlan.MaterializedDropPaths"/>: none while staging, one per listed issue at the build). The memory
/// the process holds is written to the test output as an informational benchmark, never asserted. Run alone, so that
/// figure is not disturbed by parallel tests.
/// </summary>
[Collection(ProjectionMemoryGroup.Name)]
public class OpenEhrPlanProjectionMemoryTests(ITestOutputHelper output)
{
    [Fact]
    public void GivenManyAcceptedWritesEachDroppingManyMembers_WhenStaged_ThenOnlyCompactRecordsAreHeldAndPathsAreBuiltOnlyForListedIssues()
    {
        // 100 groups x 300 dropped preferred terms. Holding a full path per drop until the build would keep megabytes
        // of text (more, the longer the target path) for at most 254 listable issues.
        var fixture = new PlanFixture(PlanTemplate.BoundedTemplate);
        var target = Code("SNOMED-CT", "1");
        target.PreferredTerm = "one";
        var write = new OpenEhrWrite(fixture.Target(PlanTemplate.BoundedNote + "/value"),
            new DvText { Value = "note", Mappings = [.. Enumerable.Repeat(new TermMapping { Match = '=', Target = target }, 300)] }) { Projectable = true };
        fixture.Plan.Stage(Origin(10), OpenEhrScope.Root, [write]).ShouldBeTrue();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        for (var i = 1; i < 100; i++)
        {
            fixture.Plan.Stage(Origin(10 + i), OpenEhrScope.Root, [write]).ShouldBeTrue();
        }

        var held = GC.GetTotalMemory(forceFullCollection: true) - before;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Benchmark (informational, not asserted): {held:N0} bytes held after staging 99 more groups of 300 drops each."));
        fixture.Plan.RetainedDropNodes.ShouldBeInRange(OpenEhrWritePlan.MaxRetainedDropNodes - 2, OpenEhrWritePlan.MaxRetainedDropNodes);
        fixture.Plan.MaterializedDropPaths.ShouldBe(0);

        fixture.Build(Context() with { TemplateId = PlanTemplate.BoundedTemplateId, HealthCareFacility = new PartyIdentified { Name = "Lab" } });

        var issues = fixture.Diagnostics.Issues;
        issues.Count.ShouldBe(SourceLimits.MaxIssues - 1);
        issues.Take(issues.Count - 1).ShouldAllBe(issue => issue.Code == FhirConnectIssueCodes.UndeclaredMember);
        fixture.Plan.MaterializedDropPaths.ShouldBe(issues.Count - 1);
        (issues[0].Line, issues[0].OpenEhrPath).ShouldBe((10, PlanTemplate.BoundedNote + "/value/mappings[1]/target/preferred_term"));
        (issues[^2].Line, issues[^2].OpenEhrPath).ShouldBe((10, PlanTemplate.BoundedNote + "/value/mappings[254]/target/preferred_term"));
        (issues[^1].Code, issues[^1].Message).ShouldBe((FhirConnectIssueCodes.InputLimit, "more issues were found than are listed; the fidelity still counts them"));
        fixture.Diagnostics.Fidelity.ShouldBe(Fidelity.Lossy);
    }
}