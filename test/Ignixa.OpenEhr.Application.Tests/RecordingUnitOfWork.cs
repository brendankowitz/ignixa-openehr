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
    private Func<ContributionWrite, Task>? _beforeCommit;
    private Func<ContributionWrite, Task>? _afterCommit;

    /// <summary>Gets the contributions passed to <see cref="CommitAsync"/>, in call order, whatever the result.</summary>
    public IReadOnlyList<ContributionWrite> Commits => _commits;

    /// <summary>
    /// Runs <paramref name="action"/> once, with the contribution, right after the next commit returns (whatever its
    /// result) and before the caller sees the result: a deterministic stand-in for a concurrent writer.
    /// </summary>
    public void AfterNextCommit(Func<ContributionWrite, Task> action) => _afterCommit = action;

    /// <summary>
    /// Runs <paramref name="action"/> once, with the contribution, right before the next commit reaches the inner unit of
    /// work: a deterministic stand-in for a concurrent writer between a handler's reads and its commit.
    /// </summary>
    public void BeforeNextCommit(Func<ContributionWrite, Task> action) => _beforeCommit = action;

    public async Task<CommitResult> CommitAsync(
        TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
    {
        _commits.Add(contribution);
        if (_beforeCommit is { } before)
        {
            _beforeCommit = null;
            await before(contribution);
        }

        CommitResult result = await inner.CommitAsync(tenantId, contribution, ingestion, cancellationToken);
        if (_afterCommit is { } action)
        {
            _afterCommit = null;
            await action(contribution);
        }

        return result;
    }
}
