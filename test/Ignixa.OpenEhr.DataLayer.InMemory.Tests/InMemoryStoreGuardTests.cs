// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

public sealed class InMemoryStoreGuardTests
{
    private static readonly CancellationToken Token = CancellationToken.None;

    [Fact]
    public async Task GivenDefaultTenantId_WhenAnyPortMethodIsCalled_ThenItThrowsArgumentException()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        TenantId none = default;
        var ehrId = Guid.NewGuid();
        var uid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        Dictionary<string, Func<Task>> calls = new()
        {
            ["UnitOfWork.CommitAsync"] = () => stores.UnitOfWork.CommitAsync(
                none, TestWrites.NewEhr(ehrId, uid, null, TestRm.At(1)), null, Token),
            ["Ehrs.GetAsync"] = () => stores.Ehrs.GetAsync(none, ehrId, Token),
            ["Subjects.FindEhrIdAsync"] = () => stores.Subjects.FindEhrIdAsync(none, new SubjectKey("ns", "1"), Token),
            ["VersionedObjects.GetVersionedObjectAsync"] = () => stores.VersionedObjects.GetVersionedObjectAsync(none, ehrId, uid, Token),
            ["VersionedObjects.GetLatestVersionAsync"] = () => stores.VersionedObjects.GetLatestVersionAsync(none, ehrId, uid, Token),
            ["VersionedObjects.GetVersionAsync"] = () => stores.VersionedObjects.GetVersionAsync(none, ehrId, TestRm.VersionId(uid, 1), Token),
            ["VersionedObjects.GetVersionAtTimeAsync"] = () => stores.VersionedObjects.GetVersionAtTimeAsync(none, ehrId, uid, TestRm.At(1), Token),
            ["VersionedObjects.GetVersionsAsync"] = () => stores.VersionedObjects.GetVersionsAsync(none, ehrId, uid, Token),
            ["Contributions.GetAsync"] = () => stores.Contributions.GetAsync(none, ehrId, uid, Token),
            ["Templates.AddAsync"] = () => stores.Templates.AddAsync(none, new TemplateRecord("t", "<t/>", null, null, TestRm.At(1)), Token),
            ["Templates.GetAsync"] = () => stores.Templates.GetAsync(none, "t", Token),
            ["Templates.ListAsync"] = () => stores.Templates.ListAsync(none, Token),
            ["Ingestion.GetReceiptAsync"] = () => stores.Ingestion.GetReceiptAsync(none, receipt, Token),
            ["Ingestion.RecordFailureAsync"] = () => stores.Ingestion.RecordFailureAsync(none, receipt, "x", 1, Token),
            ["Ingestion.GetAssociationAsync"] = () => stores.Ingestion.GetAssociationAsync(none, receipt.Resource, Token),
            ["Ingestion.GetCheckpointAsync"] = () => stores.Ingestion.GetCheckpointAsync(none, TestWrites.SourceEndpoint, Token),
        };

        foreach ((string name, Func<Task> call) in calls)
        {
            await Should.ThrowAsync<ArgumentException>(call, name);
        }
    }

    [Fact]
    public async Task GivenCancelledToken_WhenAPortMethodIsCalled_ThenTheTaskIsCancelled()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => stores.Ehrs.GetAsync(new TenantId(1), Guid.NewGuid(), cancellation.Token));
    }

    [Fact]
    public async Task GivenReusedContributionUid_WhenCommitted_ThenThrowsAndNothingChanges()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        var tenant = new TenantId(1);
        var ehrId = Guid.NewGuid();
        ContributionWrite first = TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(1));
        await stores.UnitOfWork.CommitAsync(tenant, first, null, Token);
        var compositionUid = Guid.NewGuid();
        ContributionWrite reused = TestWrites.Contribution(
            ehrId, TestRm.At(2), [TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(2))], uid: first.Uid);

        await Should.ThrowAsync<ArgumentException>(() => stores.UnitOfWork.CommitAsync(tenant, reused, null, Token));

        (await stores.VersionedObjects.GetVersionedObjectAsync(tenant, ehrId, compositionUid, Token)).ShouldBeNull();
    }
}
