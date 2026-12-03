// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

/// <summary>
/// ADR 2612 puts non-.NET assets in the tree (the Robot Framework conformance runner under
/// <c>test/conformance</c>, compose files under <c>deploy/</c>). The rules look only at <c>*.csproj</c>
/// files, so such assets must never be reported as unpaired, unlisted or unsourced projects.
/// </summary>
public class NonDotNetAssetsTests
{
    private static FixtureRepo RepoWithConformanceRunnerAndNoProjects() => new FixtureRepo()
        .Touch("All.slnx", "<Solution />")
        .Touch("test/conformance/README.md")
        .Touch("test/conformance/requirements.txt")
        .Touch("test/conformance/robot/ehr.robot")
        .Touch("test/conformance/robot/obj/generated.robot")
        .Touch("test/conformance/package.json")
        .Touch("deploy/docker-compose.yml");

    [Fact]
    public void GivenConformanceRunnerWithoutProjects_WhenCheckingSolutionMembership_ThenNoViolations()
    {
        using var repo = RepoWithConformanceRunnerAndNoProjects();

        SolutionMembershipRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenConformanceRunnerWithoutProjects_WhenCheckingTestProjectPairing_ThenNoViolations()
    {
        using var repo = RepoWithConformanceRunnerAndNoProjects();

        TestProjectPairingRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenConformanceRunnerWithoutProjects_WhenCheckingVendorSources_ThenNoViolations()
    {
        using var repo = RepoWithConformanceRunnerAndNoProjects();

        VendorSourceRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenConformanceRunnerNextToAnUnlistedProject_WhenCheckingSolutionMembership_ThenOnlyTheProjectIsReported()
    {
        using var repo = RepoWithConformanceRunnerAndNoProjects()
            .Touch("test/Ignixa.OpenEhr.E2ETests/Ignixa.OpenEhr.E2ETests.csproj");

        SolutionMembershipRule.Check(repo.Root)
            .ShouldBe(["test/Ignixa.OpenEhr.E2ETests/Ignixa.OpenEhr.E2ETests.csproj is not listed in All.slnx"]);
    }
}
