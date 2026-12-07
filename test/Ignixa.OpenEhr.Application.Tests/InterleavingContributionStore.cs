// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another store, but can run an action right after the next contribution existence check: a
/// deterministic stand-in for a concurrent writer that commits between a handler's uid lookup and its later reads.
/// </summary>
public sealed class InterleavingContributionStore(IContributionStore inner) : IContributionStore
{
    private Func<Task>? _interleave;

    public void AfterNextExistsCheck(Func<Task> action) => _interleave = action;

    public async Task<bool> ExistsAsync(TenantId tenantId, Guid contributionUid, CancellationToken cancellationToken)
    {
        bool exists = await inner.ExistsAsync(tenantId, contributionUid, cancellationToken);
        if (_interleave is { } action)
        {
            _interleave = null;
            await action();
        }

        return exists;
    }

    public Task<ContributionRecord?> GetAsync(
        TenantId tenantId, Guid ehrId, Guid contributionUid, CancellationToken cancellationToken) =>
        inner.GetAsync(tenantId, ehrId, contributionUid, cancellationToken);
}
