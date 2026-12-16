// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Advances the checkpoint of a source endpoint (the one <see cref="IIngestionStore.GetCheckpointAsync"/> reads) by
/// compare-and-set, so two runners of one tenant's sync job that read the same checkpoint cannot both move it, and a
/// late runner cannot move it backwards. An optional port of the store that implements <see cref="IIngestionStore"/>:
/// the application finds it on that store instance (<c>ingestion as IIngestionCheckpointStore</c>) and the FHIR sync
/// job refuses to run for a store without it. Implementations are singletons and must be thread-safe (see
/// <see cref="ITemplateStore"/>); data is tenant-scoped, so nothing one tenant does is seen by another.
/// </summary>
/// <remarks>
/// It is not in the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers:
/// a store implements it once it subscribes to the DataLayer test support's opt-in
/// <c>IngestionCheckpointStoreContractTests</c> suite (the in-memory store and the SQL Server store both do).
/// </remarks>
public interface IIngestionCheckpointStore
{
    /// <summary>
    /// Sets the checkpoint of <paramref name="sourceEndpoint"/> to <paramref name="nextCheckpoint"/> if, atomically (under the
    /// tenant's lock or in one transaction), the stored checkpoint is still <paramref name="expected"/> (null: none is
    /// set) and <paramref name="nextCheckpoint"/> is later than it. Instants compare as <see cref="DateTimeOffset"/> does (the
    /// same instant in another offset is equal). Endpoints compare ordinally, as for <see cref="IIngestionStore.GetCheckpointAsync"/>.
    /// </summary>
    /// <param name="tenantId">The tenant whose checkpoint it is.</param>
    /// <param name="sourceEndpoint">The source endpoint.</param>
    /// <param name="expected">The checkpoint the caller read, or null when it read none.</param>
    /// <param name="nextCheckpoint">The checkpoint to set.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>
    /// True when the checkpoint was set; false, with nothing changed, when the stored checkpoint is not
    /// <paramref name="expected"/> (another writer moved it) or <paramref name="nextCheckpoint"/> is not later than it (a
    /// checkpoint never moves backwards or stays put through this call).
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="sourceEndpoint"/> is null.</exception>
    Task<bool> TryAdvanceCheckpointAsync(
        TenantId tenantId,
        string sourceEndpoint,
        DateTimeOffset? expected,
        DateTimeOffset nextCheckpoint,
        CancellationToken cancellationToken);
}
