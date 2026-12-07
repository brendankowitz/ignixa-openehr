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

/// <summary>
/// Contract of the trust-boundary guards every store must enforce, so a caller bug cannot reach another tenant's data:
/// the default <see cref="TenantId"/> is rejected by every port method, and a contribution uid is used only once.
/// </summary>
public abstract class PortGuardContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenDefaultTenantId_WhenAnyPortMethodIsCalled_ThenItThrowsArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TenantId none = default;
        var ehrId = Guid.NewGuid();
        var uid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        CancellationToken token = CancellationToken.None;
        Dictionary<string, Func<Task>> calls = new()
        {
            ["UnitOfWork.CommitAsync"] = () => stores.UnitOfWork.CommitAsync(
                none, TestWrites.NewEhr(ehrId, uid, null, TestRm.At(1)), null, token),
            ["Ehrs.GetAsync"] = () => stores.Ehrs.GetAsync(none, ehrId, token),
            ["Subjects.FindEhrIdAsync"] = () => stores.Subjects.FindEhrIdAsync(none, SubjectA, token),
            ["VersionedObjects.GetVersionedObjectAsync"] = () => stores.VersionedObjects.GetVersionedObjectAsync(none, ehrId, uid, token),
            ["VersionedObjects.GetLatestVersionAsync"] = () => stores.VersionedObjects.GetLatestVersionAsync(none, ehrId, uid, token),
            ["VersionedObjects.GetVersionAsync"] = () => stores.VersionedObjects.GetVersionAsync(none, ehrId, TestRm.VersionId(uid, 1), token),
            ["VersionedObjects.GetVersionAtTimeAsync"] = () => stores.VersionedObjects.GetVersionAtTimeAsync(none, ehrId, uid, TestRm.At(1), token),
            ["VersionedObjects.GetVersionsAsync"] = () => stores.VersionedObjects.GetVersionsAsync(none, ehrId, uid, token),
            ["Contributions.GetAsync"] = () => stores.Contributions.GetAsync(none, ehrId, uid, token),
            ["Templates.AddAsync"] = () => stores.Templates.AddAsync(none, new TemplateRecord("t", "<t/>", null, null, TestRm.At(1)), token),
            ["Templates.GetAsync"] = () => stores.Templates.GetAsync(none, "t", token),
            ["Templates.ListAsync"] = () => stores.Templates.ListAsync(none, token),
            ["Ingestion.GetReceiptAsync"] = () => stores.Ingestion.GetReceiptAsync(none, receipt, token),
            ["Ingestion.RecordFailureAsync"] = () => stores.Ingestion.RecordFailureAsync(none, receipt, "x", 1, token),
            ["Ingestion.GetAssociationAsync"] = () => stores.Ingestion.GetAssociationAsync(none, receipt.Resource, token),
            ["Ingestion.GetCheckpointAsync"] = () => stores.Ingestion.GetCheckpointAsync(none, TestWrites.SourceEndpoint, token),
        };

        foreach ((string name, Func<Task> call) in calls)
        {
            await Should.ThrowAsync<ArgumentException>(call, name);
        }
    }

    [Fact]
    public async Task GivenReusedContributionUid_WhenCommitted_ThenThrowsAndNothingChanges()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        ContributionWrite first = TestWrites.CreateComposition(ehr.EhrId, Guid.NewGuid(), TestRm.At(1));
        await CommitAsync(stores, Tenant1, first);
        var compositionUid = Guid.NewGuid();
        ContributionWrite reused = TestWrites.Contribution(
            ehr.EhrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2))], uid: first.Uid);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.UnitOfWork.CommitAsync(Tenant1, reused, null, CancellationToken.None));

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldBeNull();
    }
}
