// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.Tests;

/// <summary>
/// Delegates to another unit of work and records every contribution a handler asks it to commit, so a test can see
/// what reached the store boundary (or that nothing did). It declares <see cref="IEnforcesSubjectLinkIdentity"/> and
/// <see cref="IEnforcesTemplateRevisions"/>, so it must wrap a unit of work that declares both (the in-memory store).
/// </summary>
public sealed class RecordingUnitOfWork(IOpenEhrUnitOfWork inner) : IEnforcesSubjectLinkIdentity, IEnforcesTemplateRevisions
{
    private readonly List<ContributionWrite> _commits = [];

    /// <summary>Gets the contributions passed to <see cref="CommitAsync"/>, in call order, whatever the result.</summary>
    public IReadOnlyList<ContributionWrite> Commits => _commits;

    public Task<CommitResult> CommitAsync(
        TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
    {
        _commits.Add(contribution);
        return inner.CommitAsync(tenantId, contribution, ingestion, cancellationToken);
    }
}
