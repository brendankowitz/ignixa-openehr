// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// The directory writes (create, update, delete) over the in-memory store: versioning through the shared committer, the
/// one-directory-per-EHR rule, the <c>If-Match</c> answers ITS-REST gives this resource (412 for every stale one, delete
/// included), restore after delete, and the EHR's modifiability.
/// </summary>
public sealed class DirectoryWriteTests
{
    private const string SystemId = ApplicationHarness.SystemIdA;
    private readonly DirectoryHarness _directory = new();

    [Fact]
    public async Task GivenAnEhr_WhenTheDirectoryIsCreated_ThenVersionOneHoldsAServerStampedCopyOfTheFolder()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        Folder folder = OpenEhrTestRm.Folder("my root");
        folder.Uid = new HierObjectId { Value = Guid.NewGuid().ToString("D") };

        VersionView created = (await _directory.CreateAsync(ehr.EhrId, folder)).Value;

        created.Uid.TrunkVersion.ShouldBe(1);
        created.Uid.CreatingSystemId.ShouldBe(SystemId);
        created.PrecedingVersionUid.ShouldBeNull();
        created.CommitAudit.ChangeType!.DefiningCode!.CodeString.ShouldBe(OpenEhrTerms.Creation);
        Folder stored = created.Data.ShouldBeOfType<Folder>();
        stored.ShouldNotBeSameAs(folder);
        stored.Uid.ShouldBeOfType<ObjectVersionId>().Value.ShouldBe(created.Uid.Value);
        stored.Name!.Value.ShouldBe("my root");
        folder.Uid.ShouldBeOfType<HierObjectId>();
        (await _directory.App.Store.GetDirectoryUidAsync(DirectoryHarness.Tenant, ehr.EhrId, CancellationToken.None))
            .ShouldBe(Guid.Parse(created.Uid.ObjectIdPart));
    }

    [Fact]
    public async Task GivenAnUnknownEhr_WhenADirectoryIsCreated_ThenEhrNotFound()
    {
        var ehrId = Guid.NewGuid();

        (await _directory.CreateAsync(ehrId, OpenEhrTestRm.Folder())).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(ehrId));
    }

    [Fact]
    public async Task GivenAnEhrWithADirectory_WhenAnotherIsCreated_ThenAlreadyExistsAndTheFirstIsKept()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();

        OpenEhrResult<VersionView> again = await _directory.CreateAsync(ehr.EhrId, OpenEhrTestRm.Folder("other"));

        again.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists("The EHR already has a directory."));
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.Version.Uid.Value.ShouldBe(first.Uid.Value);
    }

    [Fact]
    public async Task GivenAnEhrThatIsNotModifiable_WhenItsDirectoryIsCreatedUpdatedOrDeleted_ThenNotModifiableBeforeAnyCommitIsAttempted()
    {
        EhrView locked = await _directory.CreateEhrAsync(OpenEhrTestRm.EhrStatus(isModifiable: false));
        (await _directory.CreateAsync(locked.EhrId, OpenEhrTestRm.Folder())).Problem
            .ShouldBe(new OpenEhrProblem.NotModifiable(locked.EhrId));

        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        _directory.App.Time.Advance(TimeSpan.FromMinutes(1));
        (await _directory.App.UpdateEhrStatus.HandleAsync(
            new UpdateEhrStatusCommand(DirectoryHarness.Tenant, ehr.EhrId, ehr.EhrStatus.Uid, OpenEhrTestRm.EhrStatus(isModifiable: false), AuditInput.Empty),
            CancellationToken.None)).IsSuccess.ShouldBeTrue();

        (await _directory.UpdateAsync(ehr.EhrId, directory.Uid.Value!, OpenEhrTestRm.Folder())).Problem
            .ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        (await _directory.DeleteAsync(ehr.EhrId, directory.Uid.Value!)).Problem
            .ShouldBe(new OpenEhrProblem.NotModifiable(ehr.EhrId));
        (await _directory.GetAsync(ehr.EhrId)).Value.Version.Uid.Value.ShouldBe(directory.Uid.Value);

        // The committer's own check answered each one: the only directory write that reached the store is the create.
        _directory.UnitOfWork.Commits.ShouldHaveSingleItem().Versions.ShouldHaveSingleItem().Uid.Value.ShouldBe(directory.Uid.Value);
    }

    [Fact]
    public async Task GivenTheLatestVersionAsIfMatch_WhenTheDirectoryIsUpdated_ThenTheNextVersionHoldsTheNewFolder()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        _directory.App.Time.Advance(TimeSpan.FromMinutes(1));

        VersionView updated = (await _directory.UpdateAsync(ehr.EhrId, first.Uid.Value!, OpenEhrTestRm.Folder("renamed"))).Value;

        updated.Uid.Value.ShouldBe($"{first.Uid.ObjectIdPart}::{SystemId}::2");
        updated.PrecedingVersionUid!.Value.ShouldBe(first.Uid.Value);
        updated.CommitAudit.ChangeType!.DefiningCode!.CodeString.ShouldBe(OpenEhrTerms.Modification);
        updated.Data.ShouldBeOfType<Folder>().Uid!.Value.ShouldBe(updated.Uid.Value);
        (await _directory.GetAsync(ehr.EhrId)).Value.Folder!.Name!.Value.ShouldBe("renamed");
    }

    [Fact]
    public async Task GivenAStaleIfMatch_WhenTheDirectoryIsUpdated_ThenVersionConflictCarriesTheLatestVersionUid()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView second = (await _directory.UpdateAsync(ehr.EhrId, first.Uid.Value!, OpenEhrTestRm.Folder("second"))).Value;

        OpenEhrResult<VersionView> stale = await _directory.UpdateAsync(ehr.EhrId, first.Uid.Value!, OpenEhrTestRm.Folder("third"));

        OpenEhrProblem.VersionConflict conflict = stale.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>();
        conflict.LatestVersionUid.Value.ShouldBe(second.Uid.Value);
        conflict.Message.ShouldBe("The preceding version is not the latest version of the versioned object.");
    }

    [Fact]
    public async Task GivenAnIfMatchNamingAVersionOfAnotherObject_WhenTheDirectoryIsUpdatedOrDeleted_ThenVersionConflictNamesTheDirectorysLatest()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView composition = await _directory.App.CreateCompositionAsync(DirectoryHarness.Tenant, ehr.EhrId);

        OpenEhrResult<VersionView> update = await _directory.UpdateAsync(ehr.EhrId, composition.Uid.Value!, OpenEhrTestRm.Folder());
        OpenEhrResult<VersionView> delete = await _directory.DeleteAsync(ehr.EhrId, composition.Uid.Value!);

        update.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(directory.Uid.Value);
        delete.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(directory.Uid.Value);
        (await _directory.App.GetComposition.HandleAsync(
            new GetCompositionQuery(DirectoryHarness.Tenant, ehr.EhrId, composition.Uid.ObjectIdPart, null), CancellationToken.None))
            .Value.IsDeleted.ShouldBeFalse();
    }

    [Theory]
    [InlineData("not a version uid")]
    [InlineData("")]
    public async Task GivenAMalformedIfMatch_WhenTheDirectoryIsUpdatedOrDeleted_ThenInvalidBeforeTheEhrIsLookedUp(string ifMatch)
    {
        var unknownEhr = Guid.NewGuid();

        (await _directory.UpdateAsync(unknownEhr, ifMatch, OpenEhrTestRm.Folder())).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>()
            .Errors.ShouldBe(["preceding_version_uid is not a valid OBJECT_VERSION_ID."]);
        (await _directory.DeleteAsync(unknownEhr, ifMatch)).Problem.ShouldBeOfType<OpenEhrProblem.Invalid>()
            .Errors.ShouldBe(["preceding_version_uid is not a valid OBJECT_VERSION_ID."]);
    }

    [Fact]
    public async Task GivenAFolderWhoseUidNamesAnotherObject_WhenTheDirectoryIsUpdated_ThenInvalid()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        Folder folder = OpenEhrTestRm.Folder();
        folder.Uid = new HierObjectId { Value = Guid.NewGuid().ToString("D") };

        OpenEhrResult<VersionView> result = await _directory.UpdateAsync(ehr.EhrId, directory.Uid.Value!, folder);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["FOLDER.uid does not name the versioned object being updated."]);
    }

    [Fact]
    public async Task GivenAFolderWhoseUidNamesTheDirectory_WhenTheDirectoryIsUpdated_ThenTheServerUidReplacesIt()
    {
        (EhrView ehr, VersionView directory) = await _directory.CreateEhrWithDirectoryAsync();
        Folder folder = OpenEhrTestRm.Folder();
        folder.Uid = new HierObjectId { Value = directory.Uid.ObjectIdPart };

        VersionView updated = (await _directory.UpdateAsync(ehr.EhrId, directory.Uid.Value!, folder)).Value;

        updated.Data!.Uid!.Value.ShouldBe(updated.Uid.Value);
    }

    [Fact]
    public async Task GivenAnEhrWithoutADirectoryOrNoEhr_WhenTheDirectoryIsUpdatedOrDeleted_ThenNotFoundOrEhrNotFound()
    {
        EhrView ehr = await _directory.CreateEhrAsync();
        var unknownEhr = Guid.NewGuid();
        string anyVersion = $"{Guid.NewGuid():D}::{SystemId}::1";

        (await _directory.UpdateAsync(ehr.EhrId, anyVersion, OpenEhrTestRm.Folder())).Problem
            .ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory."));
        (await _directory.DeleteAsync(ehr.EhrId, anyVersion)).Problem
            .ShouldBe(new OpenEhrProblem.NotFound("The EHR has no directory."));
        (await _directory.UpdateAsync(unknownEhr, anyVersion, OpenEhrTestRm.Folder())).Problem
            .ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr));
        (await _directory.DeleteAsync(unknownEhr, anyVersion)).Problem
            .ShouldBe(new OpenEhrProblem.EhrNotFound(unknownEhr));
    }

    [Fact]
    public async Task GivenTheLatestVersionAsIfMatch_WhenTheDirectoryIsDeleted_ThenADeletionIsTheLatestVersionAndTheLinkStays()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        _directory.App.Time.Advance(TimeSpan.FromMinutes(1));

        VersionView deleted = (await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!)).Value;

        deleted.IsDeleted.ShouldBeTrue();
        deleted.Data.ShouldBeNull();
        deleted.Uid.TrunkVersion.ShouldBe(2);
        deleted.CommitAudit.ChangeType!.DefiningCode!.CodeString.ShouldBe(OpenEhrTerms.Deleted);
        (await _directory.GetAsync(ehr.EhrId)).Value.IsDeleted.ShouldBeTrue();
        (await _directory.App.Store.GetDirectoryUidAsync(DirectoryHarness.Tenant, ehr.EhrId, CancellationToken.None))
            .ShouldBe(Guid.Parse(first.Uid.ObjectIdPart));
    }

    [Fact]
    public async Task GivenAStaleIfMatch_WhenTheDirectoryIsDeleted_ThenVersionConflictRatherThanNotLatest()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView second = (await _directory.UpdateAsync(ehr.EhrId, first.Uid.Value!, OpenEhrTestRm.Folder("second"))).Value;

        OpenEhrResult<VersionView> stale = await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!);

        OpenEhrProblem.VersionConflict conflict = stale.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>();
        conflict.LatestVersionUid.Value.ShouldBe(second.Uid.Value);
        (await _directory.GetAsync(ehr.EhrId)).Value.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task GivenACompetingVersionCommittedAfterTheDeleteWasPlanned_WhenTheStoreAnswersNotLatest_ThenVersionConflictCarriesTheNewLatest()
    {
        // The committer finds the If-Match the latest; the competing version lands before the delete reaches the store,
        // so the stale answer is the store's NotLatest, which this route answers as the 412 VersionConflict.
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        ObjectVersionId competing = CompeteBeforeNextCommit(ehr, first);

        OpenEhrResult<VersionView> stale = await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!);

        OpenEhrProblem.VersionConflict conflict = stale.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>();
        conflict.LatestVersionUid.Value.ShouldBe(competing.Value);
        conflict.Message.ShouldBe("The preceding version is not the latest version of the versioned object.");
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.IsDeleted.ShouldBeFalse();
        latest.Version.Uid.Value.ShouldBe(competing.Value);
    }

    [Fact]
    public async Task GivenACompetingVersionCommittedAfterTheUpdateWasPlanned_WhenTheStoreAnswersVersionConflict_ThenVersionConflictCarriesTheNewLatest()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        ObjectVersionId competing = CompeteBeforeNextCommit(ehr, first);

        OpenEhrResult<VersionView> stale = await _directory.UpdateAsync(ehr.EhrId, first.Uid.Value!, OpenEhrTestRm.Folder("mine"));

        OpenEhrProblem.VersionConflict conflict = stale.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>();
        conflict.LatestVersionUid.Value.ShouldBe(competing.Value);
        (await _directory.GetAsync(ehr.EhrId)).Value.Folder!.Name!.Value.ShouldBe("competing");
    }

    [Fact]
    public async Task GivenADeletedDirectory_WhenItIsDeletedAgain_ThenInvalidAlreadyDeleted()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView deleted = (await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!)).Value;

        OpenEhrResult<VersionView> again = await _directory.DeleteAsync(ehr.EhrId, deleted.Uid.Value!);
        OpenEhrResult<VersionView> staleAgain = await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!);

        again.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The directory is already deleted."]);
        staleAgain.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(deleted.Uid.Value);
    }

    [Fact]
    public async Task GivenADeletedDirectory_WhenItIsUpdatedWithTheDeletionAsIfMatch_ThenItIsRestoredAndACreateIsStillRefused()
    {
        (EhrView ehr, VersionView first) = await _directory.CreateEhrWithDirectoryAsync();
        VersionView deleted = (await _directory.DeleteAsync(ehr.EhrId, first.Uid.Value!)).Value;
        (await _directory.CreateAsync(ehr.EhrId, OpenEhrTestRm.Folder())).Problem
            .ShouldBe(new OpenEhrProblem.AlreadyExists("The EHR already has a directory."));

        VersionView restored = (await _directory.UpdateAsync(ehr.EhrId, deleted.Uid.Value!, OpenEhrTestRm.Folder("restored"))).Value;

        restored.Uid.Value.ShouldBe($"{first.Uid.ObjectIdPart}::{SystemId}::3");
        DirectoryView latest = (await _directory.GetAsync(ehr.EhrId)).Value;
        latest.IsDeleted.ShouldBeFalse();
        latest.Folder!.Name!.Value.ShouldBe("restored");
    }

    // Arranges a competing update of the directory, committed straight to the store just before the handler's own commit
    // reaches it (after the handler read the latest version), and returns the uid that is then the latest.
    private ObjectVersionId CompeteBeforeNextCommit(EhrView ehr, VersionView first)
    {
        Guid folderUid = Guid.Parse(first.Uid.ObjectIdPart);
        ContributionWrite competing = OpenEhrTestWrites.Contribution(
            ehr.EhrId,
            first.TimeCommitted.AddMinutes(1),
            [OpenEhrTestWrites.UpdateFolderVersion(folderUid, 2, first.TimeCommitted.AddMinutes(1), "competing", first.Uid)]);
        _directory.UnitOfWork.BeforeNextCommit = async () =>
            (await _directory.App.Store.CommitAsync(DirectoryHarness.Tenant, competing, null, CancellationToken.None))
                .ShouldBeOfType<CommitResult.Committed>();
        return competing.Versions[0].Uid;
    }
}