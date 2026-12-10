// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Reads ingestion bookkeeping (receipts, associations, checkpoints) and records failures. Success is recorded
/// inside <see cref="IOpenEhrUnitOfWork.CommitAsync"/> through an <see cref="IngestionWrite"/>. Implementations are
/// singletons and must be thread-safe (see <see cref="ITemplateStore"/>).
/// </summary>
public interface IIngestionStore
{
    /// <summary>Gets the receipt for a source version, or null if none was recorded.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<SourceReceipt?> GetReceiptAsync(TenantId tenantId, SourceVersionKey key, CancellationToken cancellationToken);

    /// <summary>
    /// Records a failed attempt: increments the attempts and stores <paramref name="errorMessage"/>; the state becomes
    /// <see cref="ReceiptState.Failed"/> once attempts reach <paramref name="maxAttempts"/>, otherwise
    /// <see cref="ReceiptState.Pending"/>. A <see cref="ReceiptState.Committed"/> receipt is returned unchanged.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxAttempts"/> is less than 1.</exception>
    Task<SourceReceipt> RecordFailureAsync(
        TenantId tenantId, SourceVersionKey key, string errorMessage, int maxAttempts, CancellationToken cancellationToken);

    /// <summary>Gets the association of a source resource, or null if none exists.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<SourceAssociation?> GetAssociationAsync(
        TenantId tenantId, SourceResourceKey key, CancellationToken cancellationToken);

    /// <summary>Gets the checkpoint of a source endpoint, or null if none is set.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<DateTimeOffset?> GetCheckpointAsync(TenantId tenantId, string sourceEndpoint, CancellationToken cancellationToken);
}
