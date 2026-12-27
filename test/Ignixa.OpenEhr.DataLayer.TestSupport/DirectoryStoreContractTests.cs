// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the optional <see cref="IFolderStore"/> capability: the EHR directory, a versioned FOLDER per EHR. A store
/// implements it on the instance that is its <see cref="IVersionedObjectStore"/> and its <see cref="IOpenEhrUnitOfWork"/>.
/// A DataLayer subscribes (subclasses this suite) once its store implements the capability, and every test then fails if
/// it does not; a DataLayer whose store lacks it does not subclass it, so it runs none of these tests rather than passing
/// them vacuously (xUnit 2 has no runtime skip). A store without it answers 501 for every directory operation and is never
/// given a FOLDER version. The race cases start two writes together, released by one barrier with a swept start offset,
/// and assert that exactly one of them wins and the stored state is the winner's.
/// </summary>
public abstract class DirectoryStoreContractTests : OpenEhrStoreContractTestBase
{
    // Each race test runs this many independent races (a fresh EHR and directory each).
    private const int RaceIterations = 50;

    // The growth, in SpinWait iterations, of the start offset between the two sides of successive races (see RaceAsync).
    private const int RaceOffsetStep = 400;

    [Fact]
    public async Task GivenAnEhr_WhenAFolderIsCreated_ThenItIsTheEhrsDirectoryAndReadsBackAsAFolder()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();

        CommitResult.Committed committed = await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));

        (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(folderUid);
        VersionedObjectRecord record = (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None))
            .ShouldNotBeNull();
        record.Kind.ShouldBe(VersionedObjectKind.Folder);
        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None))
            .ShouldNotBeNull();
        latest.Kind.ShouldBe(VersionedObjectKind.Folder);
        latest.ContributionUid.ShouldBe(committed.Contribution.Uid);
        Folder folder = latest.Data.ShouldBeOfType<Folder>();
        folder.Uid.ShouldBeOfType<ObjectVersionId>().Value.ShouldBe(VersionText(folderUid, 1));
        folder.Name!.Value.ShouldBe("root");
        Folder episodes = folder.Folders.ShouldNotBeNull().ShouldHaveSingleItem();
        episodes.Name!.Value.ShouldBe("episodes");
        ObjectRef item = episodes.Items.ShouldNotBeNull().ShouldHaveSingleItem();
        item.Type.ShouldBe("VERSIONED_COMPOSITION");
        item.Id.ShouldBeOfType<HierObjectId>().Value.ShouldBe("8f1f6d3c-4a2b-4c5d-9e6f-708192a3b4c5");
    }

    [Fact]
    public async Task GivenAnEhrWithoutADirectoryOrNoEhr_WhenTheDirectoryUidIsRead_ThenItIsNull()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, Guid.NewGuid());

        (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
        (await Folders(stores).GetDirectoryUidAsync(Tenant1, Guid.NewGuid(), CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAnEhrWithADirectory_WhenAnotherFolderIsCreated_ThenItIsDirectoryAlreadyExistsAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var first = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, first, TestRm.At(1)));
        var second = Guid.NewGuid();
        ContributionWrite again = TestWrites.CreateFolder(ehr.EhrId, second, TestRm.At(2), "another root");

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, again, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.DirectoryAlreadyExists(ehr.EhrId));
        await AssertNotAppliedAsync(stores, Tenant1, ehr.EhrId, second, again);
        (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(first);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, first, CancellationToken.None)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnEhrWithADirectory_WhenAFolderIsCreatedAgainWithTheDirectorysOwnUid_ThenItIsDirectoryAlreadyExists()
    {
        // The one-directory rule is checked before the uid collision, so a replayed create of the same directory is told
        // the EHR has one, as IFolderStore promises, not that its object exists.
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));
        ContributionWrite again = TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(2), "again");

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, again, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.DirectoryAlreadyExists(ehr.EhrId));
        (await stores.Contributions.ExistsAsync(Tenant1, again.Uid, CancellationToken.None)).ShouldBeFalse();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenADeletedDirectory_WhenTheLinkIsReadAndAnotherFolderIsCreated_ThenTheLinkSurvivesAndTheCreateIsRefused()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));

        await CommitAsync(stores, Tenant1, TestWrites.DeleteFolder(ehr.EhrId, folderUid, 2, TestRm.At(2)));

        (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(folderUid);
        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None))
            .ShouldNotBeNull();
        latest.IsDeleted.ShouldBeTrue();
        latest.Data.ShouldBeNull();
        ContributionWrite again = TestWrites.CreateFolder(ehr.EhrId, Guid.NewGuid(), TestRm.At(3));
        (await stores.UnitOfWork.CommitAsync(Tenant1, again, null, CancellationToken.None))
            .ShouldBe(new CommitResult.DirectoryAlreadyExists(ehr.EhrId));
    }

    [Fact]
    public async Task GivenADeletedDirectory_WhenItIsUpdated_ThenTheSameVersionedObjectIsRestoredAsTheNextVersion()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));
        await CommitAsync(stores, Tenant1, TestWrites.DeleteFolder(ehr.EhrId, folderUid, 2, TestRm.At(2)));

        await CommitAsync(stores, Tenant1, TestWrites.UpdateFolder(ehr.EhrId, folderUid, 3, TestRm.At(3), "restored"));

        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None))
            .ShouldNotBeNull();
        latest.Version.ShouldBe(3);
        latest.IsDeleted.ShouldBeFalse();
        latest.Data.ShouldBeOfType<Folder>().Name!.Value.ShouldBe("restored");
        (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(folderUid);
    }

    [Fact]
    public async Task GivenADirectoryWithVersions_WhenReadByVersionAndAtTime_ThenEachVersionIsFound()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1), "first"));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateFolder(ehr.EhrId, folderUid, 2, TestRm.At(5), "second"));

        IReadOnlyList<VersionRecord> versions = await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None);
        VersionRecord? first = await stores.VersionedObjects.GetVersionAsync(Tenant1, ehr.EhrId, TestRm.VersionId(folderUid, 1), CancellationToken.None);
        VersionRecord? atThree = await stores.VersionedObjects.GetVersionAtTimeAsync(Tenant1, ehr.EhrId, folderUid, TestRm.At(3), CancellationToken.None);
        VersionRecord? beforeCreation = await stores.VersionedObjects.GetVersionAtTimeAsync(
            Tenant1, ehr.EhrId, folderUid, TestRm.At(0), CancellationToken.None);

        versions.Select(v => v.Version).ShouldBe([1, 2]);
        versions.Select(v => v.Data.ShouldBeOfType<Folder>().Name!.Value).ShouldBe(["first", "second"]);
        first.ShouldNotBeNull().Data.ShouldBeOfType<Folder>().Name!.Value.ShouldBe("first");
        atThree.ShouldNotBeNull().Version.ShouldBe(1);
        beforeCreation.ShouldBeNull();
    }

    [Fact]
    public async Task GivenADirectoryInOneTenant_WhenTheOtherTenantReadsTheSameEhrId_ThenItHasNoDirectoryAndCanCreateItsOwn()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        var ehrId = Guid.NewGuid();
        await CreateEhrAsync(stores, Tenant1, ehrId: ehrId);
        await CreateEhrAsync(stores, Tenant2, ehrId: ehrId);
        var tenant1Folder = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehrId, tenant1Folder, TestRm.At(1)));

        (await Folders(stores).GetDirectoryUidAsync(Tenant2, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant2, ehrId, tenant1Folder, CancellationToken.None)).ShouldBeNull();

        var tenant2Folder = Guid.NewGuid();
        await CommitAsync(stores, Tenant2, TestWrites.CreateFolder(ehrId, tenant2Folder, TestRm.At(1)));
        (await Folders(stores).GetDirectoryUidAsync(Tenant2, ehrId, CancellationToken.None)).ShouldBe(tenant2Folder);
        (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBe(tenant1Folder);
    }

    [Fact]
    public void GivenTwoFolderVersions_WhenAContributionIsBuilt_ThenItThrowsSoNoStoreIsGivenOne()
    {
        var ehrId = Guid.NewGuid();

        Should.Throw<ArgumentException>(() => TestWrites.Contribution(
                ehrId,
                TestRm.At(1),
                [TestWrites.CreateFolderVersion(Guid.NewGuid(), TestRm.At(1)), TestWrites.UpdateFolderVersion(Guid.NewGuid(), 2, TestRm.At(1))]))
            .ParamName.ShouldBe("versions");
    }

    [Fact]
    public async Task GivenAnEhrThatIsNotModifiable_WhenItsDirectoryIsCreatedUpdatedOrDeleted_ThenEachIsEhrNotModifiableAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds locked = await CreateEhrAsync(stores, Tenant1, isModifiable: false);
        var newFolder = Guid.NewGuid();
        ContributionWrite create = TestWrites.CreateFolder(locked.EhrId, newFolder, TestRm.At(1));

        (await stores.UnitOfWork.CommitAsync(Tenant1, create, null, CancellationToken.None))
            .ShouldBe(new CommitResult.EhrNotModifiable(locked.EhrId));
        await AssertNotAppliedAsync(stores, Tenant1, locked.EhrId, newFolder, create);
        (await Folders(stores).GetDirectoryUidAsync(Tenant1, locked.EhrId, CancellationToken.None)).ShouldBeNull();

        // A directory created while the EHR was modifiable can neither change nor be deleted once it is not.
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(ehr.EhrId, TestRm.At(2), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, null, TestRm.At(2), isModifiable: false)]));
        foreach (ContributionWrite write in (ContributionWrite[])
            [TestWrites.UpdateFolder(ehr.EhrId, folderUid, 2, TestRm.At(3)), TestWrites.DeleteFolder(ehr.EhrId, folderUid, 2, TestRm.At(3))])
        {
            (await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None)).ShouldBe(new CommitResult.EhrNotModifiable(ehr.EhrId));
            (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
        }

        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None)).Count.ShouldBe(1);
    }

    // A contribution is all or nothing: a FOLDER create (which sets the EHR's directory link) next to a version the store
    // refuses leaves the EHR's link as it was (absent if it had none, the existing directory's if it had one), no FOLDER
    // object or version, no sibling version and no contribution, whichever of the two comes first in the contribution.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAFolderCreateAndAStaleCompositionUpdate_WhenCommitted_ThenVersionConflictAndNothingOfTheContributionIsApplied(bool folderFirst)
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));
        var folderUid = Guid.NewGuid();
        ContributionWrite write = Mixed(
            ehr.EhrId,
            folderFirst,
            TestWrites.CreateFolderVersion(folderUid, TestRm.At(3)),
            TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(3), "stale", TestRm.VersionId(compositionUid, 1)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        CommitResult.VersionConflict conflict = result.ShouldBeOfType<CommitResult.VersionConflict>();
        conflict.VersionedObjectUid.ShouldBe(compositionUid);
        conflict.LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 2));
        await AssertContributionRolledBackAsync(stores, ehr.EhrId, write, folderUid, existingDirectory: null);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .Select(v => v.Version).ShouldBe([1, 2]);
        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .ShouldNotBeNull();
        latest.Version.ShouldBe(2);
        latest.IsDeleted.ShouldBeFalse();
        latest.TimeCommitted.ShouldBe(TestRm.At(2));
        latest.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Test composition");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAFolderCreateAndAStaleCompositionDelete_WhenCommitted_ThenNotLatestAndNothingOfTheContributionIsApplied(bool folderFirst)
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));
        var folderUid = Guid.NewGuid();
        ContributionWrite write = Mixed(
            ehr.EhrId,
            folderFirst,
            TestWrites.CreateFolderVersion(folderUid, TestRm.At(3)),
            TestWrites.DeleteCompositionVersion(compositionUid, 2, TestRm.At(3), expectedPreceding: TestRm.VersionId(compositionUid, 1)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        CommitResult.NotLatest stale = result.ShouldBeOfType<CommitResult.NotLatest>();
        stale.VersionedObjectUid.ShouldBe(compositionUid);
        stale.LatestVersionUid.Value.ShouldBe(VersionText(compositionUid, 2));
        await AssertContributionRolledBackAsync(stores, ehr.EhrId, write, folderUid, existingDirectory: null);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .Select(v => v.Version).ShouldBe([1, 2]);
        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .ShouldNotBeNull();
        latest.Version.ShouldBe(2);
        latest.IsDeleted.ShouldBeFalse();
        latest.TimeCommitted.ShouldBe(TestRm.At(2));
        latest.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Test composition");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAFolderCreateAndACompositionUpdateOfTheEhrStatus_WhenCommitted_ThenKindMismatchAndNothingOfTheContributionIsApplied(bool folderFirst)
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();
        ContributionWrite write = Mixed(
            ehr.EhrId,
            folderFirst,
            TestWrites.CreateFolderVersion(folderUid, TestRm.At(1)),
            TestWrites.UpdateCompositionVersion(ehr.StatusUid, 2, TestRm.At(1)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.KindMismatch(ehr.StatusUid));
        await AssertContributionRolledBackAsync(stores, ehr.EhrId, write, folderUid, existingDirectory: null);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None))
            .ShouldHaveSingleItem().Version.ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAFolderCreateAndACompositionCreateOfAnExistingUid_WhenCommitted_ThenVersionedObjectAlreadyExistsAndNothingOfTheContributionIsApplied(bool folderFirst)
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        var folderUid = Guid.NewGuid();
        ContributionWrite write = Mixed(
            ehr.EhrId,
            folderFirst,
            TestWrites.CreateFolderVersion(folderUid, TestRm.At(2)),
            TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2), "again"));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.VersionedObjectAlreadyExists(compositionUid));
        await AssertContributionRolledBackAsync(stores, ehr.EhrId, write, folderUid, existingDirectory: null);
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None))
            .ShouldHaveSingleItem().Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Test composition");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnEhrWithADirectory_WhenAFolderCreateAndACompositionCreateAreCommitted_ThenDirectoryAlreadyExistsAndTheCompositionIsNotStored(bool folderFirst)
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        (EhrIds ehr, Guid directoryUid) = await CreateDirectoryAsync(stores);
        var newFolderUid = Guid.NewGuid();
        var newCompositionUid = Guid.NewGuid();
        ContributionWrite write = Mixed(
            ehr.EhrId,
            folderFirst,
            TestWrites.CreateFolderVersion(newFolderUid, TestRm.At(2)),
            TestWrites.CreateCompositionVersion(newCompositionUid, TestRm.At(2)));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.DirectoryAlreadyExists(ehr.EhrId));
        await AssertContributionRolledBackAsync(stores, ehr.EhrId, write, newFolderUid, existingDirectory: directoryUid);
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, newCompositionUid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, newCompositionUid, CancellationToken.None)).ShouldBeEmpty();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, directoryUid, CancellationToken.None)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task GivenTwoCreatesOfADirectoryStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheLinkIsTheWinners()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
            var left = Guid.NewGuid();
            var right = Guid.NewGuid();
            ContributionWrite leftWrite = TestWrites.CreateFolder(ehr.EhrId, left, TestRm.At(1), "left");
            ContributionWrite rightWrite = TestWrites.CreateFolder(ehr.EhrId, right, TestRm.At(1), "right");

            (CommitResult leftResult, CommitResult rightResult) = await RaceAsync(stores, iteration, leftWrite, rightWrite);

            bool leftWon = leftResult is CommitResult.Committed;
            (leftWon ? rightResult : leftResult).ShouldBe(new CommitResult.DirectoryAlreadyExists(ehr.EhrId), $"iteration {iteration}");
            (leftWon ? leftResult : rightResult).ShouldBeOfType<CommitResult.Committed>($"iteration {iteration}");
            (Guid winner, Guid loser, ContributionWrite lost) = leftWon ? (left, right, rightWrite) : (right, left, leftWrite);
            (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehr.EhrId, CancellationToken.None)).ShouldBe(winner, $"iteration {iteration}");
            await AssertNotAppliedAsync(stores, Tenant1, ehr.EhrId, loser, lost);
        }
    }

    [Fact]
    public async Task GivenTwoUpdatesOfTheSameVersionStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheOtherIsAVersionConflict()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            (EhrIds ehr, Guid folderUid) = await CreateDirectoryAsync(stores);
            ContributionWrite left = TestWrites.UpdateFolder(ehr.EhrId, folderUid, 2, TestRm.At(2), "left");
            ContributionWrite right = TestWrites.UpdateFolder(ehr.EhrId, folderUid, 2, TestRm.At(2), "right");

            (CommitResult leftResult, CommitResult rightResult) = await RaceAsync(stores, iteration, left, right);

            await AssertOneWonAsync(
                stores,
                ehr,
                folderUid,
                iteration,
                (leftResult, "left", left),
                (rightResult, "right", right),
                typeof(CommitResult.VersionConflict),
                2);
        }
    }

    [Fact]
    public async Task GivenAnUpdateAndADeleteOfTheSameVersionStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheStateIsTheWinners()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            (EhrIds ehr, Guid folderUid) = await CreateDirectoryAsync(stores);
            ContributionWrite update = TestWrites.UpdateFolder(ehr.EhrId, folderUid, 2, TestRm.At(2), "updated");
            ContributionWrite delete = TestWrites.DeleteFolder(ehr.EhrId, folderUid, 2, TestRm.At(2));

            (CommitResult updated, CommitResult deleted) = await RaceAsync(stores, iteration, update, delete);

            ObjectVersionId second = TestRm.VersionId(folderUid, 2);
            if (updated is CommitResult.Committed)
            {
                ShouldBeStale(deleted, typeof(CommitResult.NotLatest), folderUid, 2, iteration);
                (await stores.Contributions.ExistsAsync(Tenant1, delete.Uid, CancellationToken.None)).ShouldBeFalse();
                (await LatestAsync(stores, ehr, folderUid)).Data.ShouldBeOfType<Folder>().Name!.Value.ShouldBe("updated");
            }
            else
            {
                ShouldBeStale(updated, typeof(CommitResult.VersionConflict), folderUid, 2, iteration);
                deleted.ShouldBeOfType<CommitResult.Committed>($"iteration {iteration}");
                (await stores.Contributions.ExistsAsync(Tenant1, update.Uid, CancellationToken.None)).ShouldBeFalse();
                (await LatestAsync(stores, ehr, folderUid)).IsDeleted.ShouldBeTrue();
            }

            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None)).Count.ShouldBe(2);
        }
    }

    [Fact]
    public async Task GivenTwoDeletesOfTheSameVersionStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheOtherIsNotLatest()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            (EhrIds ehr, Guid folderUid) = await CreateDirectoryAsync(stores);
            ContributionWrite left = TestWrites.DeleteFolder(ehr.EhrId, folderUid, 2, TestRm.At(2));
            ContributionWrite right = TestWrites.DeleteFolder(ehr.EhrId, folderUid, 2, TestRm.At(2));

            (CommitResult leftResult, CommitResult rightResult) = await RaceAsync(stores, iteration, left, right);

            bool leftWon = leftResult is CommitResult.Committed;
            ShouldBeStale(leftWon ? rightResult : leftResult, typeof(CommitResult.NotLatest), folderUid, 2, iteration);
            (leftWon ? leftResult : rightResult).ShouldBeOfType<CommitResult.Committed>($"iteration {iteration}");
            (await stores.Contributions.ExistsAsync(Tenant1, (leftWon ? right : left).Uid, CancellationToken.None)).ShouldBeFalse();
            (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None)).Count.ShouldBe(2);
            (await LatestAsync(stores, ehr, folderUid)).IsDeleted.ShouldBeTrue();
        }
    }

    [Fact]
    public async Task GivenTwoRestoresOfADeletedDirectoryStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheOtherIsAVersionConflict()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            (EhrIds ehr, Guid folderUid) = await CreateDirectoryAsync(stores);
            await CommitAsync(stores, Tenant1, TestWrites.DeleteFolder(ehr.EhrId, folderUid, 2, TestRm.At(2)));
            ContributionWrite left = TestWrites.UpdateFolder(ehr.EhrId, folderUid, 3, TestRm.At(3), "left");
            ContributionWrite right = TestWrites.UpdateFolder(ehr.EhrId, folderUid, 3, TestRm.At(3), "right");

            (CommitResult leftResult, CommitResult rightResult) = await RaceAsync(stores, iteration, left, right);

            await AssertOneWonAsync(
                stores,
                ehr,
                folderUid,
                iteration,
                (leftResult, "left", left),
                (rightResult, "right", right),
                typeof(CommitResult.VersionConflict),
                3);
        }
    }

    [Fact]
    public async Task GivenADirectoryUpdateAndAnEhrStatusLockStartedTogether_WhenBothComplete_ThenTheUpdateAppliesOnlyIfItCameFirst()
    {
        OpenEhrStoreSet stores = await CreateFolderStoresAsync();
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            (EhrIds ehr, Guid folderUid) = await CreateDirectoryAsync(stores);
            ContributionWrite update = TestWrites.UpdateFolder(ehr.EhrId, folderUid, 2, TestRm.At(2), "updated");
            ContributionWrite lockEhr = TestWrites.Contribution(
                ehr.EhrId, TestRm.At(2), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, null, TestRm.At(2), isModifiable: false)]);

            (CommitResult updated, CommitResult locked) = await RaceAsync(stores, iteration, update, lockEhr);

            locked.ShouldBeOfType<CommitResult.Committed>($"iteration {iteration}: an EHR_STATUS change is allowed whatever the EHR's state");
            IReadOnlyList<VersionRecord> versions = await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None);
            if (updated is CommitResult.Committed)
            {
                versions.Count.ShouldBe(2, $"iteration {iteration}");
            }
            else
            {
                updated.ShouldBe(new CommitResult.EhrNotModifiable(ehr.EhrId), $"iteration {iteration}");
                versions.Count.ShouldBe(1, $"iteration {iteration}");
                (await stores.Contributions.ExistsAsync(Tenant1, update.Uid, CancellationToken.None)).ShouldBeFalse();
            }
        }
    }

    // The suite needs the capability on both instances: reads through the versioned object store, writes through the unit of work.
    private async Task<OpenEhrStoreSet> CreateFolderStoresAsync()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        stores.Folders.ShouldNotBeNull();
        (stores.UnitOfWork as IFolderStore).ShouldNotBeNull();
        return stores;
    }

    private static IFolderStore Folders(OpenEhrStoreSet stores) => stores.Folders.ShouldNotBeNull();

    private async Task<(EhrIds Ehr, Guid FolderUid)> CreateDirectoryAsync(OpenEhrStoreSet stores)
    {
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var folderUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateFolder(ehr.EhrId, folderUid, TestRm.At(1)));
        return (ehr, folderUid);
    }

    private async Task<VersionRecord> LatestAsync(OpenEhrStoreSet stores, EhrIds ehr, Guid folderUid) =>
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, folderUid, CancellationToken.None)).ShouldNotBeNull();

    // Exactly one of two writes of the same next version committed; the other is the expected conflict and left nothing.
    private async Task AssertOneWonAsync(
        OpenEhrStoreSet stores,
        EhrIds ehr,
        Guid folderUid,
        int iteration,
        (CommitResult Result, string Name, ContributionWrite Write) left,
        (CommitResult Result, string Name, ContributionWrite Write) right,
        Type expectedLoss,
        int latestTrunk)
    {
        bool leftWon = left.Result is CommitResult.Committed;
        var (winner, loser) = leftWon ? (left, right) : (right, left);
        winner.Result.ShouldBeOfType<CommitResult.Committed>($"iteration {iteration}");
        ShouldBeStale(loser.Result, expectedLoss, folderUid, latestTrunk, iteration);
        (await stores.Contributions.ExistsAsync(Tenant1, loser.Write.Uid, CancellationToken.None)).ShouldBeFalse();
        (await LatestAsync(stores, ehr, folderUid)).Data.ShouldBeOfType<Folder>().Name!.Value.ShouldBe(winner.Name, $"iteration {iteration}");
    }

    // A stale write: a VersionConflict (update) or NotLatest (delete) naming the directory and its latest version. The
    // records hold a mutable OBJECT_VERSION_ID, so they are compared by their parts.
    private static void ShouldBeStale(CommitResult result, Type expected, Guid folderUid, int latestTrunk, int iteration)
    {
        result.GetType().ShouldBe(expected, $"iteration {iteration}");
        (Guid uid, ObjectVersionId latest) = result switch
        {
            CommitResult.VersionConflict conflict => (conflict.VersionedObjectUid, conflict.LatestVersionUid),
            CommitResult.NotLatest notLatest => (notLatest.VersionedObjectUid, notLatest.LatestVersionUid),
            _ => throw new InvalidOperationException("Not a stale write."),
        };
        uid.ShouldBe(folderUid, $"iteration {iteration}");
        latest.Value.ShouldBe(VersionText(folderUid, latestTrunk), $"iteration {iteration}");
    }

    // The contribution of a FOLDER version and one sibling, the FOLDER first or last (the store must not leave an earlier
    // write applied, nor let a later one through).
    private static ContributionWrite Mixed(Guid ehrId, bool folderFirst, VersionWrite folder, VersionWrite sibling)
    {
        VersionWrite[] versions = folderFirst ? [folder, sibling] : [sibling, folder];
        return TestWrites.Contribution(ehrId, TestRm.At(3), versions);
    }

    // A refused contribution left the directory link as it was, no FOLDER object or version of its FOLDER, and no contribution.
    private async Task AssertContributionRolledBackAsync(
        OpenEhrStoreSet stores, Guid ehrId, ContributionWrite write, Guid refusedFolderUid, Guid? existingDirectory)
    {
        (await Folders(stores).GetDirectoryUidAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBe(existingDirectory);
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, refusedFolderUid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehrId, refusedFolderUid, CancellationToken.None)).ShouldBeEmpty();
        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    private static async Task AssertNotAppliedAsync(
        OpenEhrStoreSet stores, TenantId tenantId, Guid ehrId, Guid folderUid, ContributionWrite write)
    {
        (await stores.VersionedObjects.GetVersionedObjectAsync(tenantId, ehrId, folderUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.ExistsAsync(tenantId, write.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    // Starts the two commits on two thread-pool threads released together by one barrier (each blocks in SignalAndWait
    // until both have arrived), so neither is already done when the other begins. After the barrier one side spins for an
    // offset that grows with the iteration, the side alternating, so the races sweep the start of each commit across the
    // other's: a store's check-to-write window is hit wherever it lies, not only at a simultaneous start.
    private async Task<(CommitResult Left, CommitResult Right)> RaceAsync(
        OpenEhrStoreSet stores, int iteration, ContributionWrite left, ContributionWrite right)
    {
        int offset = (iteration / 2) * RaceOffsetStep;
        bool rightWaits = iteration % 2 == 0;
        using var barrier = new Barrier(participantCount: 2);
        Task<CommitResult> Gated(ContributionWrite write, int spins)
        {
            // Bounded, so a store that blocks one side forever fails the test instead of hanging it.
            barrier.SignalAndWait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the other side of the race never started");
            Thread.SpinWait(spins);
            return stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);
        }

        Task<CommitResult> leftTask = Task.Run(() => Gated(left, rightWaits ? 0 : offset));
        Task<CommitResult> rightTask = Task.Run(() => Gated(right, rightWaits ? offset : 0));
        await Task.WhenAll(leftTask, rightTask);
        return (await leftTask, await rightTask);
    }
}
