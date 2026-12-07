// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Shared plumbing of the port contract suites. xUnit creates one instance per test, so each test calls
/// <see cref="CreateStoresAsync"/> for its own empty store.
/// </summary>
public abstract class OpenEhrStoreContractTestBase
{
    protected static readonly TenantId Tenant1 = new(1);
    protected static readonly TenantId Tenant2 = new(2);
    protected static readonly SubjectKey SubjectA = new("test-ns", "subject-a");
    protected static readonly SubjectKey SubjectB = new("test-ns", "subject-b");

    /// <summary>Creates a new, empty store exposing every port. The store factory hook of each DataLayer.</summary>
    protected abstract Task<OpenEhrStoreSet> CreateStoresAsync();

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
        int minutes = 0)
    {
        var ids = new EhrIds(ehrId ?? Guid.NewGuid(), Guid.NewGuid());
        await CommitAsync(
            stores,
            tenantId,
            OpenEhrTestWrites.NewEhr(ids.EhrId, ids.StatusUid, subject, OpenEhrTestRm.At(minutes)));
        return ids;
    }

    /// <summary>Creates composition <paramref name="compositionUid"/> in the EHR as version 1.</summary>
    protected static Task<CommitResult.Committed> CreateCompositionAsync(
        OpenEhrStoreSet stores, TenantId tenantId, Guid ehrId, Guid compositionUid, int minutes = 1) =>
        CommitAsync(
            stores,
            tenantId,
            OpenEhrTestWrites.CreateComposition(ehrId, compositionUid, OpenEhrTestRm.At(minutes)));

    /// <summary>The ids of an EHR created by <see cref="CreateEhrAsync"/>.</summary>
    protected sealed record EhrIds(Guid EhrId, Guid StatusUid);

    /// <summary>The text of <c>objectUid::test-system::trunk</c>.</summary>
    protected static string VersionText(Guid objectUid, int trunk) => OpenEhrTestRm.VersionId(objectUid, trunk).Value!;
}
