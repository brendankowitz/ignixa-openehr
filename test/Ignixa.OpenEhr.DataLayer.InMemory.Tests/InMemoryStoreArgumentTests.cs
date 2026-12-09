// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>Argument and cancellation behaviour that is specific to the synchronous in-memory store.</summary>
public sealed class InMemoryStoreArgumentTests
{
    private static readonly CancellationToken Token = CancellationToken.None;

    [Fact]
    public async Task GivenCancelledToken_WhenAPortMethodIsCalled_ThenTheTaskIsCancelled()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => stores.Ehrs.GetAsync(stores.Tenant1, Guid.NewGuid(), cancellation.Token));
    }

    [Fact]
    public async Task GivenNullReferenceArgument_WhenAPortMethodIsCalled_ThenItThrowsArgumentNullException()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        TenantId tenant = stores.Tenant1;
        var ehrId = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        Dictionary<string, Func<Task>> calls = new()
        {
            ["UnitOfWork.CommitAsync(contribution)"] = () => stores.UnitOfWork.CommitAsync(tenant, null!, null, Token),
            ["Subjects.FindEhrIdAsync(subject)"] = () => stores.Subjects.FindEhrIdAsync(tenant, null!, Token),
            ["VersionedObjects.GetVersionAsync(versionUid)"] = () => stores.VersionedObjects.GetVersionAsync(tenant, ehrId, null!, Token),
            ["Templates.AddAsync(templateRecord)"] = () => stores.Templates.AddAsync(tenant, null!, Token),
            ["Templates.GetAsync(templateId)"] = () => stores.Templates.GetAsync(tenant, null!, Token),
            ["Ingestion.GetReceiptAsync(key)"] = () => stores.Ingestion.GetReceiptAsync(tenant, null!, Token),
            ["Ingestion.RecordFailureAsync(key)"] = () => stores.Ingestion.RecordFailureAsync(tenant, null!, "x", 1, Token),
            ["Ingestion.RecordFailureAsync(errorMessage)"] = () => stores.Ingestion.RecordFailureAsync(tenant, receipt, null!, 1, Token),
            ["Ingestion.GetAssociationAsync(key)"] = () => stores.Ingestion.GetAssociationAsync(tenant, null!, Token),
            ["Ingestion.GetCheckpointAsync(sourceEndpoint)"] = () => stores.Ingestion.GetCheckpointAsync(tenant, null!, Token),
        };

        foreach ((string name, Func<Task> call) in calls)
        {
            await Should.ThrowAsync<ArgumentNullException>(call, name);
        }
    }
}
