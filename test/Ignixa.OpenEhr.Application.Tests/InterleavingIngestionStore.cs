// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another store, but can run an action right after a receipt or association read, returning what was read
/// before the action ran: a deterministic stand-in for a concurrent writer that commits between a handler's ingestion
/// reads and its commit.
/// </summary>
public sealed class InterleavingIngestionStore(IIngestionStore inner) : IIngestionStore
{
    private Func<Task>? _afterReceipt;
    private Func<Task>? _afterAssociation;

    /// <summary>Runs <paramref name="action"/> once, after the next receipt read.</summary>
    public void AfterNextReceiptRead(Func<Task> action) => _afterReceipt = action;

    /// <summary>Runs <paramref name="action"/> once, after the next association read.</summary>
    public void AfterNextAssociationRead(Func<Task> action) => _afterAssociation = action;

    public async Task<SourceReceipt?> GetReceiptAsync(TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken)
    {
        SourceReceipt? receipt = await inner.GetReceiptAsync(tenantId, key, cancellationToken);
        if (_afterReceipt is { } action)
        {
            _afterReceipt = null;
            await action();
        }

        return receipt;
    }

    public async Task<SourceAssociation?> GetAssociationAsync(TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken)
    {
        SourceAssociation? association = await inner.GetAssociationAsync(tenantId, key, cancellationToken);
        if (_afterAssociation is { } action)
        {
            _afterAssociation = null;
            await action();
        }

        return association;
    }

    public Task<SourceReceipt> RecordFailureAsync(
        TenantId tenantId, SourceVersionKey key, string errorMessage, int maxAttempts, CancellationToken cancellationToken) =>
        inner.RecordFailureAsync(tenantId, key, errorMessage, maxAttempts, cancellationToken);

    public Task<DateTimeOffset?> GetCheckpointAsync(TenantId tenantId, string sourceEndpoint, CancellationToken cancellationToken) =>
        inner.GetCheckpointAsync(tenantId, sourceEndpoint, cancellationToken);
}
