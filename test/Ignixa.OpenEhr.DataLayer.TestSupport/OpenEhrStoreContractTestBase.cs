// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Shared plumbing of the port contract suites. xUnit creates one instance per test, and each test calls
/// <see cref="CreateStoresAsync"/> once; the two tenants of that call are then <see cref="Tenant1"/> and
/// <see cref="Tenant2"/>. A test uses no other tenant, so one store (database) can serve every test of a run.
/// </summary>
public abstract class OpenEhrStoreContractTestBase
{
    protected static readonly SubjectKey SubjectA = new("test-ns", "subject-a");
    protected static readonly SubjectKey SubjectB = new("test-ns", "subject-b");

    /// <summary>Gets the first tenant of the current test; valid once <see cref="CreateStoresAsync"/> has run.</summary>
    protected TenantId Tenant1 { get; private set; }

    /// <summary>Gets the second tenant of the current test; valid once <see cref="CreateStoresAsync"/> has run.</summary>
    protected TenantId Tenant2 { get; private set; }

    /// <summary>
    /// The store factory hook of each DataLayer: returns the store ports plus two distinct tenants that hold no data
    /// (and no templates, receipts or checkpoints). The store itself may be shared with other tests running in
    /// parallel, which is why the tenants are allocated by the hook (unique per call) rather than fixed by the suite.
    /// </summary>
    protected abstract Task<OpenEhrStoreSet> AllocateStoresAsync();

    /// <summary>Allocates the stores and tenants of the current test through <see cref="AllocateStoresAsync"/>.</summary>
    protected async Task<OpenEhrStoreSet> CreateStoresAsync()
    {
        OpenEhrStoreSet stores = await AllocateStoresAsync();
        stores.Tenant1.IsDefault.ShouldBeFalse();
        stores.Tenant2.IsDefault.ShouldBeFalse();
        stores.Tenant1.ShouldNotBe(stores.Tenant2);
        Tenant1 = stores.Tenant1;
        Tenant2 = stores.Tenant2;
        return stores;
    }

    /// <summary>Commits <paramref name="contribution"/> and fails the test unless it is committed.</summary>
    protected static async Task<CommitResult.Committed> CommitAsync(
        OpenEhrStoreSet stores,
        TenantId tenantId,
        ContributionWrite contribution,
        IngestionWrite? ingestion = null)
    {
        CommitResult result = await stores.UnitOfWork.CommitAsync(tenantId, contribution, ingestion, CancellationToken.None);
        return result.ShouldBeOfType<CommitResult.Committed>();
    }

    /// <summary>Creates an EHR (and its EHR_STATUS version 1) and returns the ids.</summary>
    protected static async Task<EhrIds> CreateEhrAsync(
        OpenEhrStoreSet stores,
        TenantId tenantId,
        SubjectKey? subject = null,
        Guid? ehrId = null,
        int minutes = 0,
        bool isModifiable = true)
    {
        var ids = new EhrIds(ehrId ?? Guid.NewGuid(), Guid.NewGuid());
        await CommitAsync(
            stores,
            tenantId,
            OpenEhrTestWrites.NewEhr(ids.EhrId, ids.StatusUid, subject, OpenEhrTestRm.At(minutes), isModifiable));
        return ids;
    }

    /// <summary>Creates composition <paramref name="compositionUid"/> in the EHR as version 1.</summary>
    protected static Task<CommitResult.Committed> CreateCompositionAsync(
        OpenEhrStoreSet stores, TenantId tenantId, Guid ehrId, Guid compositionUid, int minutes = 1) =>
        CommitAsync(
            stores,
            tenantId,
            OpenEhrTestWrites.CreateComposition(ehrId, compositionUid, OpenEhrTestRm.At(minutes)));

    /// <summary>
    /// Asserts the subject link of the EHR agrees with its stored latest EHR_STATUS, which names <paramref name="first"/>
    /// or <paramref name="second"/>: the EHR is found by the subject the stored status names, and not by the other one.
    /// </summary>
    protected static async Task AssertLinkFollowsTheStoredStatusAsync(
        OpenEhrStoreSet stores, TenantId tenantId, Guid ehrId, Guid statusUid, SubjectKey first, SubjectKey second)
    {
        VersionRecord latest = (await stores.VersionedObjects.GetLatestVersionAsync(tenantId, ehrId, statusUid, CancellationToken.None))
            .ShouldNotBeNull();
        SubjectKey.TryFromEhrStatus(latest.Data.ShouldBeOfType<EhrStatus>(), out SubjectKey? stored).ShouldBeTrue();
        stored.ShouldNotBeNull().ShouldBeOneOf(first, second);
        SubjectKey other = stored == first ? second : first;
        (await stores.Subjects.FindEhrIdAsync(tenantId, stored, CancellationToken.None)).ShouldBe(ehrId);
        (await stores.Subjects.FindEhrIdAsync(tenantId, other, CancellationToken.None)).ShouldBeNull();
    }

    /// <summary>The ids of an EHR created by <see cref="CreateEhrAsync"/>.</summary>
    protected sealed record EhrIds(Guid EhrId, Guid StatusUid);

    /// <summary>The text of <c>objectUid::test-system::trunk</c>.</summary>
    protected static string VersionText(Guid objectUid, int trunk) => OpenEhrTestRm.VersionId(objectUid, trunk).Value!;
}
