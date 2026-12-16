// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the whole subject-link precondition of a contribution (<see cref="ContributionWrite.ExpectedSubjectLink"/>,
/// C-DOMAIN@2): a commit that states it applies only while its EHR's link has the stated key, scheme and party type (for a
/// new EHR, the link its EHR_STATUS names), and otherwise returns <see cref="CommitResult.SubjectLinkMismatch"/> with
/// nothing applied, the ingestion write included, at the point of the order <see cref="ContributionWrite.ExpectedSubject"/>
/// is checked. A DataLayer subscribes (subclasses this suite) once its store enforces it, alongside
/// <see cref="SubjectLinkPreconditionContractTests"/>; a subscribing store's unit of work declares
/// <see cref="IEnforcesSubjectLinkIdentity"/>, which this suite checks. A DataLayer whose store compares the key alone
/// keeps subscribing to <see cref="SubjectLinkPreconditionContractTests"/> only, and runs none of these tests rather than
/// passing them vacuously (xUnit 2 has no runtime skip).
/// </summary>
public abstract class SubjectLinkIdentityPreconditionContractTests : OpenEhrStoreContractTestBase
{
    private const string OtherScheme = "mrn";
    private const string OtherPartyType = "ORGANISATION";

    [Fact]
    public async Task GivenAStoreThatEnforcesTheWholeLink_WhenItsUnitOfWorkIsInspected_ThenItDeclaresIt()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();

        stores.UnitOfWork.ShouldBeAssignableTo<IEnforcesSubjectLinkIdentity>();
    }

    [Fact]
    public async Task GivenAnEhrWhoseLinkHasTheKeySchemeAndPartyType_WhenACommitExpectsThatLink_ThenItIsCommitted()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, Expecting(TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)), TestRm.LinkOf(SubjectA)));

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenTheLinksSchemeChangedUnderTheSameKeyAfterTheWriterLookedItUp_WhenTheCommitExpectsTheFirstLink_ThenSubjectLinkMismatchAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");

        // The writer looks the subject up and plans; then a concurrent EHR_STATUS update keeps the key but changes the id's
        // scheme, so the EHR is still found by the key but names another party.
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
        ContributionWrite planned = Expecting(TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(2)), TestRm.LinkOf(SubjectA));
        IngestionWrite ingestion = TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(10));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(ehr.EhrId, TestRm.At(1), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectA, TestRm.At(1), scheme: OtherScheme)]));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, planned, ingestion, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, planned, compositionUid, receipt);
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehr.EhrId);
    }

    [Fact]
    public async Task GivenTheLinksPartyTypeChangedUnderTheSameKey_WhenACommitExpectsTheFirstLink_ThenSubjectLinkMismatchAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");
        ContributionWrite planned = Expecting(TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(2)), TestRm.LinkOf(SubjectA));
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(ehr.EhrId, TestRm.At(1), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectA, TestRm.At(1), partyType: OtherPartyType)]));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1, planned, TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(10)), CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, planned, compositionUid, receipt);
    }

    [Theory]
    [InlineData("TEST", TestRm.SubjectPartyType)]
    [InlineData("test ", TestRm.SubjectPartyType)]
    [InlineData(TestRm.SubjectScheme, "person")]
    [InlineData(TestRm.SubjectScheme, "PERSON ")]
    public async Task GivenAnEhrLinked_WhenTheExpectedSchemeOrPartyTypeDiffersOnlyOrdinally_ThenSubjectLinkMismatch(string scheme, string partyType)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        ContributionWrite write = Expecting(
            TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)), new SubjectLinkIdentity(SubjectA, scheme, partyType));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
    }

    [Fact]
    public async Task GivenANewEhrCreatedWithTheLink_WhenItsFirstContributionExpectsIt_ThenItIsCommittedAndLinked()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();

        await CommitAsync(stores, Tenant1, Expecting(NewEhrWithComposition(ehrId, SubjectA, TestRm.SubjectScheme, compositionUid), TestRm.LinkOf(SubjectA)));

        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehrId);
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenANewEhrCreatedWithTheKeyInAnotherScheme_WhenItsFirstContributionExpectsTheLink_ThenSubjectLinkMismatchAndNoEhrIsCreated()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            Expecting(NewEhrWithComposition(ehrId, SubjectA, OtherScheme, Guid.NewGuid()), TestRm.LinkOf(SubjectA)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehrId));
        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenAContributionThatWouldChangeTheLinksScheme_WhenItExpectsTheNewLink_ThenTheCurrentLinkStillDecides()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        ContributionWrite write = Expecting(
            TestWrites.Contribution(ehr.EhrId, TestRm.At(1), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectA, TestRm.At(1), scheme: OtherScheme)]),
            new SubjectLinkIdentity(SubjectA, OtherScheme, TestRm.SubjectPartyType));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None))
            .ShouldNotBeNull().Uid.Value.ShouldBe(VersionText(ehr.StatusUid, 1));
    }

    // F165's order holds for the whole link: it is checked where the key is, before the duplicate contribution uid.
    [Fact]
    public async Task GivenTheLinksSchemeChangedAndAContributionUidAlreadyUsed_WhenACommitExpectsTheFirstLink_ThenSubjectLinkMismatchIsReportedBeforeContributionAlreadyExists()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        ContributionWrite change = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(1), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectA, TestRm.At(1), scheme: OtherScheme)]);
        await CommitAsync(stores, Tenant1, change);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = Expecting(
            TestWrites.Contribution(ehr.EhrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2))], uid: change.Uid),
            TestRm.LinkOf(SubjectA));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
    }

    // F167: the whole link is checked where the key is, before the backdating checks, so a write that is both backdated and
    // names a link the EHR does not have reports the mismatch. The control (the same write stating no link) throws.
    [Fact]
    public async Task GivenTheLinksSchemeChangedAndAContributionCommittedBeforeItsEhrWasCreated_WhenACommitExpectsTheFirstLink_ThenSubjectLinkMismatchIsReportedBeforeTheBackdatingIsThrown()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA, minutes: 5);
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.Contribution(ehr.EhrId, TestRm.At(6), [TestWrites.UpdateEhrStatusVersion(ehr.StatusUid, 2, SubjectA, TestRm.At(6), scheme: OtherScheme)]));
        var compositionUid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion(versionId: "1");
        ContributionWrite backdated = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(4), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(4))]);
        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, backdated, null, CancellationToken.None));

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant1,
            Expecting(backdated, TestRm.LinkOf(SubjectA)),
            TestWrites.Ingestion(receipt, ehr.EhrId, compositionUid, TestRm.At(10)),
            CancellationToken.None);

        result.ShouldBe(new CommitResult.SubjectLinkMismatch(ehr.EhrId));
        await AssertNothingAppliedAsync(stores, ehr.EhrId, backdated, compositionUid, receipt);
    }

    [Fact]
    public async Task GivenAnEhrThatDoesNotExist_WhenACommitExpectsALink_ThenEhrNotFoundIsReportedFirst()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        ContributionWrite write = Expecting(TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(1)), TestRm.LinkOf(SubjectA));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotFound(ehrId));
    }

    // The invariant of ContributionWrite.ExpectedSubjectLink, checked by the store: the link's key is the stated subject.
    [Fact]
    public async Task GivenALinkWithoutAnExpectedSubject_WhenCommitted_ThenArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)) with
        {
            ExpectedSubjectLink = TestRm.LinkOf(SubjectA),
        };

        await Should.ThrowAsync<ArgumentException>(() => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenALinkWhoseKeyIsNotTheExpectedSubject_WhenCommitted_ThenArgumentExceptionAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);
        var compositionUid = Guid.NewGuid();
        ContributionWrite write = TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1)) with
        {
            ExpectedSubject = SubjectA,
            ExpectedSubjectLink = TestRm.LinkOf(SubjectB),
        };

        await Should.ThrowAsync<ArgumentException>(() => stores.UnitOfWork.CommitAsync(Tenant1, write, null, CancellationToken.None));

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
    }

    private static ContributionWrite Expecting(ContributionWrite contribution, SubjectLinkIdentity link) =>
        contribution with { ExpectedSubject = link.Key, ExpectedSubjectLink = link };

    private static ContributionWrite NewEhrWithComposition(Guid ehrId, SubjectKey subject, string scheme, Guid compositionUid) =>
        TestWrites.Contribution(
            ehrId,
            TestRm.At(0),
            [
                TestWrites.CreateEhrStatusVersion(Guid.NewGuid(), subject, TestRm.At(0), scheme: scheme),
                TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(0)),
            ],
            new NewEhrWrite(ehrId, TestRm.SystemId, TestRm.At(0)));

    // A refused write leaves no trace: no versioned object, no contribution, no receipt, association or checkpoint.
    private async Task AssertNothingAppliedAsync(
        OpenEhrStoreSet stores, Guid ehrId, ContributionWrite refused, Guid refusedObjectUid, SourceVersionKey refusedReceipt)
    {
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehrId, refusedObjectUid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, ehrId, refused.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetReceiptAsync(Tenant1, refusedReceipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant1, refusedReceipt.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant1, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
    }
}
