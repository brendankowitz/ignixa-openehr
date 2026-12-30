// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>Contract of tenant and EHR partitioning: no read or commit may cross a tenant or an EHR boundary.</summary>
public abstract class ScopingContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenTheSameEhrIdInTwoTenants_WhenEachIsUsed_ThenTheyAreIndependent()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CreateEhrAsync(stores, Tenant1, SubjectA, ehrId, minutes: 1);
        await CreateEhrAsync(stores, Tenant2, SubjectA, ehrId, minutes: 2);
        await CreateCompositionAsync(stores, Tenant1, ehrId, compositionUid);
        await CreateCompositionAsync(stores, Tenant2, ehrId, compositionUid, minutes: 2);

        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(5)));

        (await stores.Ehrs.GetAsync(Tenant1, ehrId, CancellationToken.None))!.TimeCreated.ShouldBe(TestRm.At(1));
        (await stores.Ehrs.GetAsync(Tenant2, ehrId, CancellationToken.None))!.TimeCreated.ShouldBe(TestRm.At(2));
        (await stores.Subjects.FindEhrIdAsync(Tenant1, SubjectA, CancellationToken.None)).ShouldBe(ehrId);
        (await stores.Subjects.FindEhrIdAsync(Tenant2, SubjectA, CancellationToken.None)).ShouldBe(ehrId);
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehrId, compositionUid, CancellationToken.None))!
            .Version.ShouldBe(2);
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant2, ehrId, compositionUid, CancellationToken.None))!
            .Version.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnEhrInOneTenant_WhenAContributionIsCommittedInAnother_ThenEhrNotFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);

        CommitResult result = await stores.UnitOfWork.CommitAsync(
            Tenant2,
            TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)),
            null,
            CancellationToken.None);

        result.ShouldBe(new CommitResult.EhrNotFound(ehr.EhrId));
    }

    // A store keyed by EHR id and object uid alone would find the other tenant's object when the EHR ids coincide.
    [Theory]
    [InlineData(VersionOperation.Update)]
    [InlineData(VersionOperation.Delete)]
    public async Task GivenObjectInOneTenantAndTheSameEhrIdInAnother_WhenChangedThroughTheOtherTenant_ThenVersionedObjectNotFoundAndTheObjectIsUnchanged(
        VersionOperation operation)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        await CreateEhrAsync(stores, Tenant1, ehrId: ehrId);
        await CreateEhrAsync(stores, Tenant2, ehrId: ehrId);
        await CreateCompositionAsync(stores, Tenant1, ehrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehrId, compositionUid, 2, TestRm.At(2)));
        ContributionWrite change = operation == VersionOperation.Update
            ? TestWrites.UpdateComposition(ehrId, compositionUid, 3, TestRm.At(3))
            : TestWrites.DeleteComposition(ehrId, compositionUid, 3, TestRm.At(3));

        CommitResult result = await stores.UnitOfWork.CommitAsync(Tenant2, change, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.VersionedObjectNotFound(compositionUid));
        IReadOnlyList<VersionRecord> versions =
            await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehrId, compositionUid, CancellationToken.None);
        versions.Select(v => v.Uid.Value).ShouldBe([VersionText(compositionUid, 1), VersionText(compositionUid, 2)]);
        versions[^1].IsDeleted.ShouldBeFalse();
        (await stores.Contributions.ExistsAsync(Tenant2, change.Uid, CancellationToken.None)).ShouldBeFalse();
        await AssertNoVersionedObjectVisibleAsync(stores, Tenant2, ehrId, compositionUid);
    }

    [Fact]
    public async Task GivenEhrAndSubjectInOneTenant_WhenReadAsAnotherTenant_ThenNothingIsFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1, SubjectA);

        (await stores.Ehrs.GetAsync(Tenant2, ehr.EhrId, CancellationToken.None)).ShouldBeNull();
        (await stores.Subjects.FindEhrIdAsync(Tenant2, SubjectA, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenVersionedObjectInOneTenant_WhenReadAsAnotherTenant_ThenEveryLookupFindsNothing()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);

        await AssertNoVersionedObjectVisibleAsync(stores, Tenant2, ehr.EhrId, compositionUid);
    }

    [Fact]
    public async Task GivenVersionedObjectInOneEhr_WhenReadThroughAnotherEhr_ThenEveryLookupFindsNothing()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds owner = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, owner.EhrId, compositionUid);

        await AssertNoVersionedObjectVisibleAsync(stores, Tenant1, other.EhrId, compositionUid);
    }

    [Fact]
    public async Task GivenContribution_WhenReadAsAnotherTenantOrThroughAnotherEhr_ThenItIsNotFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds owner = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        ContributionWrite write = TestWrites.CreateComposition(owner.EhrId, Guid.NewGuid(), TestRm.At(1));
        await CommitAsync(stores, Tenant1, write);

        (await stores.Contributions.GetAsync(Tenant1, owner.EhrId, write.Uid, CancellationToken.None)).ShouldNotBeNull();
        (await stores.Contributions.GetAsync(Tenant2, owner.EhrId, write.Uid, CancellationToken.None)).ShouldBeNull();
        (await stores.Contributions.GetAsync(Tenant1, other.EhrId, write.Uid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenContributionInOneEhr_WhenItsUidIsCheckedForExistence_ThenItExistsInItsTenantButNotInAnother()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds owner = await CreateEhrAsync(stores, Tenant1);
        await CreateEhrAsync(stores, Tenant1);
        await CreateEhrAsync(stores, Tenant2);
        ContributionWrite write = TestWrites.CreateComposition(owner.EhrId, Guid.NewGuid(), TestRm.At(1));
        await CommitAsync(stores, Tenant1, write);

        (await stores.Contributions.ExistsAsync(Tenant1, write.Uid, CancellationToken.None)).ShouldBeTrue();
        (await stores.Contributions.ExistsAsync(Tenant2, write.Uid, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenUnknownContributionUid_WhenCheckedForExistence_ThenItDoesNotExist()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1)));

        (await stores.Contributions.ExistsAsync(Tenant1, Guid.NewGuid(), CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenTemplateInOneTenant_WhenReadOrAddedInAnother_ThenTheTenantsAreIndependent()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var template = new TemplateRecord("vitals", "<template/>", "Vitals", null, TestRm.At(1));
        (await stores.Templates.AddAsync(Tenant1, template, CancellationToken.None)).ShouldBeTrue();

        (await stores.Templates.GetAsync(Tenant2, "vitals", CancellationToken.None)).ShouldBeNull();
        (await stores.Templates.ListSummariesAsync(Tenant2, CancellationToken.None)).ShouldBeEmpty();
        (await stores.Templates.AddAsync(Tenant2, template, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task GivenIngestionBookkeepingInOneTenant_WhenReadAsAnotherTenant_ThenNothingIsFoundAndTheSameReceiptCanCommit()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        var ehrId = Guid.NewGuid();
        await CreateEhrAsync(stores, Tenant1, ehrId: ehrId);
        await CreateEhrAsync(stores, Tenant2, ehrId: ehrId);
        SourceVersionKey receipt = TestWrites.SourceVersion();
        var compositionUid = Guid.NewGuid();
        await CommitAsync(
            stores,
            Tenant1,
            TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1)),
            TestWrites.Ingestion(receipt, ehrId, compositionUid, TestRm.At(1)));

        (await stores.Ingestion.GetReceiptAsync(Tenant2, receipt, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetAssociationAsync(Tenant2, receipt.Resource, CancellationToken.None)).ShouldBeNull();
        (await stores.Ingestion.GetCheckpointAsync(Tenant2, TestWrites.SourceEndpoint, CancellationToken.None)).ShouldBeNull();
        await CommitAsync(
            stores,
            Tenant2,
            TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(2)),
            TestWrites.Ingestion(receipt));
    }

    [Fact]
    public async Task GivenFailureRecordedInOneTenant_WhenTheSameReceiptIsReadOrFailedInAnother_ThenTheAttemptsAreCountedPerTenant()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        await stores.Ingestion.RecordFailureAsync(Tenant1, receipt, "tenant one", 1, CancellationToken.None);

        (await stores.Ingestion.GetReceiptAsync(Tenant2, receipt, CancellationToken.None)).ShouldBeNull();
        SourceReceipt other = await stores.Ingestion.RecordFailureAsync(Tenant2, receipt, "tenant two", 3, CancellationToken.None);

        other.ShouldBe(new SourceReceipt(receipt, ReceiptState.Pending, 1, "tenant two", null));
        (await stores.Ingestion.GetReceiptAsync(Tenant1, receipt, CancellationToken.None))
            .ShouldBe(new SourceReceipt(receipt, ReceiptState.Failed, 1, "tenant one", null));
    }

    private static async Task AssertNoVersionedObjectVisibleAsync(
        OpenEhrStoreSet stores, TenantId tenantId, Guid ehrId, Guid uid)
    {
        (await stores.VersionedObjects.GetVersionedObjectAsync(tenantId, ehrId, uid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetLatestVersionAsync(tenantId, ehrId, uid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionAsync(tenantId, ehrId, TestRm.VersionId(uid, 1), CancellationToken.None))
            .ShouldBeNull();
        (await stores.VersionedObjects.GetVersionAtTimeAsync(tenantId, ehrId, uid, TestRm.At(1000), CancellationToken.None))
            .ShouldBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(tenantId, ehrId, uid, CancellationToken.None)).ShouldBeEmpty();
    }
}
