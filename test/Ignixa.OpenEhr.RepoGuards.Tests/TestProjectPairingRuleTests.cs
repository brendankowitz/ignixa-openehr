// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

public class TestProjectPairingRuleTests
{
    [Fact]
    public void GivenSrcProjectWithMatchingTestProject_WhenChecking_ThenNoViolations()
    {
        using var repo = new FixtureRepo()
            .Touch("src/Core/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj")
            .Touch("test/Ignixa.OpenEhr.Rm.Tests/Ignixa.OpenEhr.Rm.Tests.csproj");

        TestProjectPairingRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenNoSrcDirectory_WhenChecking_ThenNoViolations()
    {
        using var repo = new FixtureRepo().Touch("test/Ignixa.OpenEhr.RepoGuards.Tests/Ignixa.OpenEhr.RepoGuards.Tests.csproj");

        TestProjectPairingRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSrcProjectWithoutTestProject_WhenChecking_ThenReportsTheExpectedTestProjectPath()
    {
        using var repo = new FixtureRepo().Touch("src/Core/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj");

        TestProjectPairingRule.Check(repo.Root).ShouldBe(
            ["src/Core/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj has no test project test/Ignixa.OpenEhr.Rm.Tests/Ignixa.OpenEhr.Rm.Tests.csproj"]);
    }

    [Fact]
    public void GivenTestDirectoryWhoseProjectFileIsNamedWrongly_WhenChecking_ThenStillReportsMissingTestProject()
    {
        using var repo = new FixtureRepo()
            .Touch("src/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj")
            .Touch("test/Ignixa.OpenEhr.Rm.Tests/Other.Tests.csproj");

        TestProjectPairingRule.Check(repo.Root).ShouldBe(
            ["src/Ignixa.OpenEhr.Rm/Ignixa.OpenEhr.Rm.csproj has no test project test/Ignixa.OpenEhr.Rm.Tests/Ignixa.OpenEhr.Rm.Tests.csproj"]);
    }

    [Fact]
    public void GivenSrcProjectOutsideTheIgnixaOpenEhrNamespace_WhenChecking_ThenItIsNotRequiredToHaveTests()
    {
        using var repo = new FixtureRepo().Touch("src/Tools/Other.Tool/Other.Tool.csproj");

        TestProjectPairingRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenProjectFilesInsideBinAndObj_WhenChecking_ThenTheyAreIgnored()
    {
        using var repo = new FixtureRepo()
            .Touch("src/Ignixa.OpenEhr.Rm/obj/Ignixa.OpenEhr.Ghost.csproj")
            .Touch("src/Ignixa.OpenEhr.Rm/bin/Ignixa.OpenEhr.Ghost2.csproj");

        TestProjectPairingRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSeveralUnpairedSrcProjects_WhenChecking_ThenEachIsReportedInPathOrder()
    {
        using var repo = new FixtureRepo()
            .Touch("src/B/Ignixa.OpenEhr.Beta/Ignixa.OpenEhr.Beta.csproj")
            .Touch("src/A/Ignixa.OpenEhr.Alpha/Ignixa.OpenEhr.Alpha.csproj");

        TestProjectPairingRule.Check(repo.Root).Count.ShouldBe(2);
        TestProjectPairingRule.Check(repo.Root)[0].ShouldStartWith("src/A/Ignixa.OpenEhr.Alpha/");
        TestProjectPairingRule.Check(repo.Root)[1].ShouldStartWith("src/B/Ignixa.OpenEhr.Beta/");
    }

    [Fact]
    public void GivenTheLiveRepository_WhenChecking_ThenEverySrcProjectHasItsTestProject()
    {
        TestProjectPairingRule.Check(RepoRoot.Find()).ShouldBeEmpty();
    }
}
