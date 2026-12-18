// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another unit of work, but runs an action before every commit it is given (and, when given, another after
/// it): a deterministic stand-in for a concurrent writer that always commits between a handler's last read and its commit
/// (and, after it, before the handler reads again). The actions must commit through another unit of work, or they would
/// run again for their own commits. It declares <see cref="IEnforcesSubjectLinkIdentity"/> and
/// <see cref="IEnforcesTemplateRevisions"/>, so it must wrap a unit of work that declares both (the in-memory store).
/// </summary>
public sealed class InterleavingUnitOfWork(IOpenEhrUnitOfWork inner, Func<Task> beforeEveryCommit, Func<Task>? afterEveryCommit = null)
    : IEnforcesSubjectLinkIdentity, IEnforcesTemplateRevisions
{
    public async Task<CommitResult> CommitAsync(
        TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
    {
        await beforeEveryCommit();
        CommitResult result = await inner.CommitAsync(tenantId, contribution, ingestion, cancellationToken);
        if (afterEveryCommit is not null)
        {
            await afterEveryCommit();
        }

        return result;
    }
}
