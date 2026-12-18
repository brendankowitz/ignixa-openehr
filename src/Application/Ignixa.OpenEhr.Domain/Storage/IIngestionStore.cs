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
    /// <remarks>
    /// A store that implements <see cref="IPhysicalDelete"/> records nothing for a source version a physical delete erased
    /// (its version digest or its source's resource digest is kept, as <see cref="IPhysicalDelete.IsSourceVersionTombstonedAsync"/>
    /// answers), checked under the same lock or transaction as the write: it throws <see cref="Purge.SourcePurgedException"/>,
    /// so no receipt brings the erased key back, and removes that version's own Pending or Failed receipt if one exists
    /// (never a committed one), in the same step. That check needs no purge key while the tenant keeps no tombstone, and
    /// throws <see cref="Purge.PurgeKeyUnavailableException"/> when a kept digest's key id has no key. A store without the
    /// capability keeps no tombstones and never throws either.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxAttempts"/> is less than 1.</exception>
    /// <exception cref="Purge.SourcePurgedException">The source version was erased by a physical delete; nothing was recorded.</exception>
    /// <exception cref="Purge.PurgeKeyUnavailableException">The tenant keeps a digest whose key id has no key; nothing was recorded.</exception>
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
