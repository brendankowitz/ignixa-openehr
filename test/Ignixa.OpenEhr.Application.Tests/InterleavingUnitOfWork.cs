// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another unit of work, but runs an action before every commit it is given: a deterministic stand-in for a
/// concurrent writer that always commits between a handler's last read and its commit. The action must commit through
/// another unit of work, or it would run again for its own commit. It declares <see cref="IEnforcesCommitPreconditions"/>,
/// so it must wrap a unit of work that does (the in-memory store).
/// </summary>
public sealed class InterleavingUnitOfWork(IOpenEhrUnitOfWork inner, Func<Task> beforeEveryCommit) : IEnforcesCommitPreconditions
{
    public async Task<CommitResult> CommitAsync(
        TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
    {
        await beforeEveryCommit();
        return await inner.CommitAsync(tenantId, contribution, ingestion, cancellationToken);
    }
}
