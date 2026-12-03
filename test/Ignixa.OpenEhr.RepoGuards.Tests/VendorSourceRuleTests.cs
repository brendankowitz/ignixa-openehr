// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.RepoGuards.Tests;

public class VendorSourceRuleTests
{
    [Fact]
    public void GivenVendorSourceWithLicenseAndSourceMd_WhenChecking_ThenNoViolations()
    {
        using var repo = new FixtureRepo().Touch("vendor/openehr/LICENSE", "Apache-2.0").Touch("vendor/openehr/SOURCE.md");

        VendorSourceRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenNoVendorDirectory_WhenChecking_ThenNoViolations()
    {
        using var repo = new FixtureRepo().Touch("README.md");

        VendorSourceRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenLooseFileDirectlyUnderVendor_WhenChecking_ThenItIsNotTreatedAsASource()
    {
        using var repo = new FixtureRepo().Touch("vendor/README.md");

        VendorSourceRule.Check(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void GivenVendorSourceWithoutLicense_WhenChecking_ThenReportsMissingLicenseForThatSource()
    {
        using var repo = new FixtureRepo().Touch("vendor/openehr/SOURCE.md");

        VendorSourceRule.Check(repo.Root).ShouldBe(["vendor/openehr is missing LICENSE"]);
    }

    [Fact]
    public void GivenVendorSourceWithoutSourceMd_WhenChecking_ThenReportsMissingSourceMdForThatSource()
    {
        using var repo = new FixtureRepo().Touch("vendor/openehr/LICENSE", "Apache-2.0");

        VendorSourceRule.Check(repo.Root).ShouldBe(["vendor/openehr is missing SOURCE.md"]);
    }

    [Fact]
    public void GivenEmptyVendorSourceDirectory_WhenChecking_ThenReportsBothFilesMissing()
    {
        using var repo = new FixtureRepo();
        Directory.CreateDirectory(Path.Combine(repo.Root, "vendor", "empty"));

        VendorSourceRule.Check(repo.Root).ShouldBe(["vendor/empty is missing LICENSE", "vendor/empty is missing SOURCE.md"]);
    }

    [Fact]
    public void GivenEmptyLicenseFile_WhenChecking_ThenReportsLicenseAsEmpty()
    {
        using var repo = new FixtureRepo().Touch("vendor/openehr/LICENSE", "   \n").Touch("vendor/openehr/SOURCE.md");

        VendorSourceRule.Check(repo.Root).ShouldBe(["vendor/openehr has an empty LICENSE"]);
    }

    [Fact]
    public void GivenLicenseUnderADifferentName_WhenChecking_ThenItDoesNotSatisfyTheRule()
    {
        using var repo = new FixtureRepo().Touch("vendor/openehr/license.txt", "Apache-2.0").Touch("vendor/openehr/SOURCE.md");

        VendorSourceRule.Check(repo.Root).ShouldBe(["vendor/openehr is missing LICENSE"]);
    }

    [Fact]
    public void GivenOneCompliantAndOneViolatingSource_WhenChecking_ThenOnlyTheViolatorIsReported()
    {
        using var repo = new FixtureRepo()
            .Touch("vendor/good/LICENSE", "MIT").Touch("vendor/good/SOURCE.md")
            .Touch("vendor/bad/SOURCE.md");

        VendorSourceRule.Check(repo.Root).ShouldBe(["vendor/bad is missing LICENSE"]);
    }

    [Fact]
    public void GivenTheLiveRepository_WhenChecking_ThenNoVendorSourceViolates()
    {
        VendorSourceRule.Check(RepoRoot.Find()).ShouldBeEmpty();
    }
}
