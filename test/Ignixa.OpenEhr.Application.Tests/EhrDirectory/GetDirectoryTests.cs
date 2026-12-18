// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The directory read: the latest version, an exact version, the version at a time, a deletion (a success the Api
/// answers 204, except by exact uid), and the <c>path</c> lookup of a sub-folder by its names.
/// </summary>
public sealed class GetDirectoryTests
{
    private const string NoFolderAtPath = "The directory has no folder at this path.";
    private readonly DirectoryHarness _directory = new();

    [Fact]
    public async Task GivenADirectory_WhenTheLatestIsRead_ThenTheRootFolderAndTheVersionAreReturned()
    {
        (EhrView ehr, VersionView created) = await _directory.CreateEhrWithDirectoryAsync();

        DirectoryView view = (await _directory.GetAsync(ehr.EhrId)).Value;

        view.IsDeleted.ShouldBeFalse();
        view.Version.Uid.Value.ShouldBe(created.Uid.Value);
        view.Version.ContributionUid.ShouldBe(created.ContributionUid);
        view.Folder.ShouldBeSameAs(view.Version.Data);
        view.Folder!.Name!.Value.ShouldBe("root");
    }

    [Fact]
    public async Task GivenTwoVersions_WhenReadByVersionUidAndAtTime_ThenEachSelectsItsVersion()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync(DirectoryHarness.Folder("first"));
        _directory.App.Time.Advance(TimeSpan.FromMinutes(10));
        VersionView second = (await _directory.UpdateAsync(ehr.EhrId, first.Uid.Value!, DirectoryHarness.Folder("second"))).Value;

        DirectoryView byUid = (await _directory.GetAsync(ehr.EhrId, versionUid: first.Uid.Value)).Value;
        DirectoryView atFirst = (await _directory.GetAsync(ehr.EhrId, atTime: first.TimeCommitted.AddMinutes(5))).Value;
        DirectoryView atSecond = (await _directory.GetAsync(ehr.EhrId, atTime: second.TimeCommitted)).Value;
        OpenEhrResult<DirectoryView> beforeCreation = await _directory.GetAsync(ehr.EhrId, atTime: first.TimeCommitted.AddMilliseconds(-1));

        byUid.Folder!.Name!.Value.ShouldBe("first");
        atFirst.Version.Uid.Value.ShouldBe(first.Uid.Value);
        atSecond.Folder!.Name!.Value.ShouldBe("second");
        beforeCreation.Problem.ShouldBe(new OpenEhrProblem.NotFound("The directory has no version at the given time."));
    }

    [Fact]
    public async Task GivenADeletedDirectory_WhenTheLatestOrAtTimeIsRead_ThenItIsADeletedResultWhateverThePath()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        _directory.App.Time.Advance(TimeSpan.FromMinutes(1));
        VersionView deleted = (await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!)).Value;

        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId, path: "no/such/folder")).Value;
        DirectoryView atTime = (await _directory.GetAsync(ehr.EhrId, atTime: deleted.TimeCommitted)).Value;
        DirectoryView beforeDeletion = (await _directory.GetAsync(ehr.EhrId, atTime: first.TimeCommitted, path: "episodes")).Value;

        latest.IsDeleted.ShouldBeTrue();
        latest.Folder.ShouldBeNull();
        latest.Version.Uid.Value.ShouldBe(deleted.Uid.Value);
        atTime.IsDeleted.ShouldBeTrue();
        beforeDeletion.IsDeleted.ShouldBeFalse();
        beforeDeletion.Folder!.Name!.Value.ShouldBe("episodes");
    }

    [Fact]
    public async Task GivenADeletedVersion_WhenReadByItsExactUid_ThenNotFound()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView deleted = (await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!)).Value;

        OpenEhrResult<DirectoryView> result = await _directory.GetAsync(ehr.EhrId, versionUid: deleted.Uid.Value);

        result.Problem.ShouldBe(new OpenEhrProblem.NotFound("The directory version with this uid is a deletion."));
        (await _directory.GetAsync(ehr.EhrId, versionUid: first.Uid.Value)).Value.Folder.ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenAVersionUidOfAnotherObjectOrUnknownVersion_WhenRead_ThenNotFound()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        var notFound = new OpenEhrProblem.NotFound("The directory has no version with this uid.");

        (await _directory.GetAsync(ehr.EhrId, versionUid: ehr.EhrStatus.Uid.Value)).Problem.ShouldBe(notFound);
        (await _directory.GetAsync(ehr.EhrId, versionUid: $"{first.Uid.ObjectIdPart}::{first.Uid.CreatingSystemId}::2")).Problem.ShouldBe(notFound);
    }

    [Fact]
    public async Task GivenAMalformedVersionUidOrBothSelectors_WhenRead_ThenInvalidBeforeTheEhrIsLookedUp()
    {
        var unknownEhr = Guid.NewGuid();

        (await _directory.GetAsync(unknownEhr, versionUid: "not a version uid")).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>()
            .Errors.ShouldBe(["version_uid is not a valid OBJECT_VERSION_ID."]);
        (await _directory.GetAsync(unknownEhr, versionUid: $"{Guid.NewGuid():D}::sys::1", atTime: DateTimeOffset.UtcNow)).Problem
            .ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["Give either a version uid or a time, not both."]);
    }

    [Fact]
    public async Task GivenNoEhrOrNoDirectory_WhenRead_ThenEhrNotFoundOrNotFound()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        var unknownEhr = Guid.NewGuid();

        (await _directory.GetAsync(unknownEhr)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr));
        (await _directory.GetAsync(ehr.EhrId)).Problem.ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/")]
    public async Task GivenNoPathOrTheRootPath_WhenRead_ThenTheRootFolderIsReturned(string? path)
    {
        (EhrView ehr, _) = await _directory.CreateEhrWithDirectoryAsync(Tree());

        DirectoryView view = (await _directory.GetAsync(ehr.EhrId, path: path)).Value;

        view.Folder.ShouldBeSameAs(view.Version.Data);
    }

    [Theory]
    [InlineData("episodes", "episodes")]
    [InlineData("/episodes", "episodes")]
    [InlineData("episodes/", "episodes")]
    [InlineData("/episodes/2026/", "2026")]
    [InlineData("episodes/2026/january", "january")]
    [InlineData("letters", "letters")]
    public async Task GivenAPathOfFolderNames_WhenRead_ThenTheFolderItNamesIsReturnedWithTheDirectorysVersion(string path, string expected)
    {
        (EhrView ehr, VersionView created) = await _directory.CreateEhrWithDirectoryAsync(Tree());

        DirectoryView view = (await _directory.GetAsync(ehr.EhrId, path: path)).Value;

        view.Folder!.Name!.Value.ShouldBe(expected);
        view.Version.Uid.Value.ShouldBe(created.Uid.Value);
        view.Version.Data.ShouldBeOfType<Folder>().Name!.Value.ShouldBe("root");
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("Episodes")]
    [InlineData("episodes ")]
    [InlineData("episodes//2026")]
    [InlineData("//episodes")]
    [InlineData("episodes/2026/january/deeper")]
    [InlineData("root")]
    public async Task GivenAPathThatNamesNoFolder_WhenRead_ThenNotFound(string path)
    {
        (EhrView ehr, _) = await _directory.CreateEhrWithDirectoryAsync(Tree());

        (await _directory.GetAsync(ehr.EhrId, path: path)).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoFolderAtPath));
    }

    [Fact]
    public async Task GivenAStoredFolderWithTwoSiblingsOfOneName_WhenAPathNamesThem_ThenNotFoundRatherThanEitherOne()
    {
        // The directory rules refuse such a FOLDER, so it is seeded through the store directly, as data written before the
        // rules (or by another writer) could be.
        EhrView ehr = await _directory.CreateEhrAsync();
        var folderUid = Guid.NewGuid();
        DateTimeOffset time = ehr.TimeCreated.AddMinutes(1);
        ObjectVersionId uid = OpenEhrTestRm.VersionId(folderUid, 1);
        Folder root = DirectoryHarness.Folder(
            "root", DirectoryHarness.Folder("twin", DirectoryHarness.Folder("inner")), DirectoryHarness.Folder("twin"), DirectoryHarness.Folder("single"));
        root.Uid = uid;
        var write = new VersionWrite(
            VersionedObjectKind.Folder, folderUid, VersionOperation.Create, uid, null, OpenEhrTestRm.Audit(time), OpenEhrTerms.Complete, time, root);
        (await _directory.App.Store.CommitAsync(
            DirectoryHarness.Tenant, OpenEhrTestWrites.Contribution(ehr.EhrId, time, [write]), null, CancellationToken.None))
            .ShouldBeOfType<CommitResult.Committed>();

        (await _directory.GetAsync(ehr.EhrId, path: "twin")).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoFolderAtPath));
        (await _directory.GetAsync(ehr.EhrId, path: "twin/inner")).Problem.ShouldBe(new OpenEhrProblem.NotFound(NoFolderAtPath));
        (await _directory.GetAsync(ehr.EhrId, path: "single")).Value.Folder!.Name!.Value.ShouldBe("single");
    }

    // root / episodes / 2026 / january, and root / letters.
    private static Folder Tree() =>
        DirectoryHarness.Folder(
            "root",
            DirectoryHarness.Folder("episodes", DirectoryHarness.Folder("2026", DirectoryHarness.Folder("january"))),
            DirectoryHarness.Folder("letters"));
}
