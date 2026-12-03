// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

public class SolutionMembershipRuleTests
{
    private const string ListedTestProject = "test/Ignixa.OpenEhr.Rm.Tests/Ignixa.OpenEhr.Rm.Tests.csproj";

    private static string Slnx(params string[] projectPaths) =>
        "<Solution>" + string.Concat(projectPaths.Select(p => $"<Project Path=\"{p}\" />")) + "</Solution>";

    [Fact]
    public void GivenEveryProjectListed_WhenChecking_ThenNoViolations()
    {
        using var repo = new FixtureRepo()
            .Touch("src/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj")
            .Touch(ListedTestProject)
            .Touch("codegen/Gen/Gen.csproj")
            .Touch("All.slnx", Slnx("src/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj", ListedTestProject, "codegen/Gen/Gen.csproj"));

        SolutionMembershipRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("src/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj")]
    [InlineData("test/Ignixa.OpenEhr.Rm.Tests/Ignixa.OpenEhr.Rm.Tests.csproj")]
    [InlineData("codegen/Gen/Gen.csproj")]
    public void GivenProjectInEachTrackedDirectoryMissingFromSolution_WhenChecking_ThenReportsIt(string unlisted)
    {
        using var repo = new FixtureRepo().Touch(unlisted).Touch("All.slnx", Slnx());

        SolutionMembershipRule.Check(repo.Root).ShouldBe([$"{unlisted} is not listed in All.slnx"]);
    }

    [Fact]
    public void GivenProjectListedInsideAFolderElement_WhenChecking_ThenItCounts()
    {
        using var repo = new FixtureRepo()
            .Touch(ListedTestProject)
            .Touch("All.slnx", $"<Solution><Folder Name=\"/test/\"><Project Path=\"{ListedTestProject}\" /></Folder></Solution>");

        SolutionMembershipRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSolutionPathUsingBackslashes_WhenChecking_ThenItMatchesTheProject()
    {
        using var repo = new FixtureRepo()
            .Touch(ListedTestProject)
            .Touch("All.slnx", Slnx(ListedTestProject.Replace('/', '\\')));

        SolutionMembershipRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSolutionListsADifferentProjectThanTheOneOnDisk_WhenChecking_ThenTheOnDiskOneIsReported()
    {
        using var repo = new FixtureRepo()
            .Touch(ListedTestProject)
            .Touch("All.slnx", Slnx("test/Ignixa.OpenEhr.Other.Tests/Ignixa.OpenEhr.Other.Tests.csproj"));

        SolutionMembershipRule.Check(repo.Root).ShouldBe([$"{ListedTestProject} is not listed in All.slnx"]);
    }

    [Fact]
    public void GivenProjectsOnlyInsideBinAndObj_WhenChecking_ThenTheyAreIgnored()
    {
        using var repo = new FixtureRepo()
            .Touch("src/Ignixa.OpenEhr.Rm/obj/Ghost.csproj")
            .Touch("test/Ignixa.OpenEhr.Rm.Tests/bin/Ghost.csproj")
            .Touch("All.slnx", Slnx());

        SolutionMembershipRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenProjectsButNoSolutionFile_WhenChecking_ThenReportsTheMissingSolution()
    {
        using var repo = new FixtureRepo().Touch(ListedTestProject);

        SolutionMembershipRule.Check(repo.Root).ShouldBe(["All.slnx is missing"]);
    }

    [Fact]
    public void GivenTheLiveRepository_WhenChecking_ThenEveryProjectIsInAllSlnx()
    {
        SolutionMembershipRule.Check(RepoRoot.Find()).ShouldBeEmpty();
    }
}
