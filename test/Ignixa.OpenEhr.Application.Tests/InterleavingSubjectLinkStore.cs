// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another store, but can run an action right after the next subject lookup: a deterministic stand-in for
/// a concurrent writer that commits between a handler's subject lookup and its later reads.
/// </summary>
public sealed class InterleavingSubjectLinkStore(ISubjectLinkStore inner) : ISubjectLinkStore
{
    private Func<Task>? _interleave;

    public void AfterNextFind(Func<Task> action) => _interleave = action;

    public async Task<Guid?> FindEhrIdAsync(TenantId tenantId, SubjectKey subject, CancellationToken cancellationToken)
    {
        Guid? ehrId = await inner.FindEhrIdAsync(tenantId, subject, cancellationToken);
        if (_interleave is { } action)
        {
            _interleave = null;
            await action();
        }

        return ehrId;
    }
}
