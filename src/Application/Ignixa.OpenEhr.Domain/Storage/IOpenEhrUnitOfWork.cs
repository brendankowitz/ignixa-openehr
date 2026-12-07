// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>Applies a contribution atomically.</summary>
public interface IOpenEhrUnitOfWork
{
    /// <summary>
    /// Validates and applies <paramref name="contribution"/> (the versions, the contribution record, any new EHR and
    /// subject link) together with the optional <paramref name="ingestion"/> bookkeeping, all or nothing. Stores that
    /// maintain a node index (SQL Server) derive the node rows from each <see cref="VersionWrite.Data"/> inside the same
    /// transaction. A failed precondition is returned as a <see cref="CommitResult"/> and applies nothing.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="tenantId"/> is the default value, a new version's trunk number is not the latest plus one (or
    /// one for a create), or a versioned object's uid is inconsistent with its version uid.
    /// </exception>
    Task<CommitResult> CommitAsync(
        TenantId tenantId,
        ContributionWrite contribution,
        IngestionWrite? ingestion,
        CancellationToken cancellationToken);
}
