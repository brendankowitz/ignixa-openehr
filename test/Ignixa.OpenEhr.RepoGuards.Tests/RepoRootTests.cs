// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

public class RepoRootTests
{
    [Fact]
    public void GivenNestedPathUnderGitFile_WhenFindingRepoRoot_ThenReturnsDirectoryHoldingTheFile()
    {
        using var repo = new FixtureRepo().Touch(".git", "gitdir: elsewhere").Touch("nested/path/file.txt");

        RepoRoot.Find(Path.Combine(repo.Root, "nested", "path")).ShouldBe(repo.Root);
    }

    [Fact]
    public void GivenNestedPathUnderGitDirectory_WhenFindingRepoRoot_ThenReturnsDirectoryHoldingIt()
    {
        using var repo = new FixtureRepo().Touch(".git/HEAD").Touch("nested/path/file.txt");

        RepoRoot.Find(Path.Combine(repo.Root, "nested", "path")).ShouldBe(repo.Root);
    }

    [Fact]
    public void GivenInnerWorktreeInsideOuterCheckout_WhenFindingRepoRoot_ThenReturnsTheInnerRoot()
    {
        using var repo = new FixtureRepo().Touch(".git/HEAD").Touch("inner/.git", "gitdir: elsewhere").Touch("inner/src/file.txt");

        RepoRoot.Find(Path.Combine(repo.Root, "inner", "src")).ShouldBe(Path.Combine(repo.Root, "inner"));
    }

    [Fact]
    public void GivenTestOutputDirectory_WhenFindingRepoRoot_ThenReturnsTheLiveRepositoryRoot()
    {
        var root = RepoRoot.Find();

        File.Exists(Path.Combine(root, "global.json")).ShouldBeTrue();
        Directory.Exists(Path.Combine(root, "test", "Ignixa.OpenEhr.RepoGuards.Tests")).ShouldBeTrue();
    }
}
