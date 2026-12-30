// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

/// <summary>
/// An in-memory template and stored query store that records every stored query call, and can let a rival win the
/// next adds: <see cref="Rivals"/> are added to the inner store just before the call that is to lose to them, so that
/// add returns false as it does when a concurrent writer took the name and version first. Thread-safe.
/// </summary>
public sealed class ScriptedStoredQueryStore : ITemplateStore, IStoredQueryStore
{
    private readonly InMemoryOpenEhrStore _inner = new();
    private readonly ConcurrentQueue<StoredQueryRecord> _adds = new();
    private int _gets;
    private int _lists;

    /// <summary>Gets the rivals to add before the next adds, one per add; an add with no rival left is not contested.</summary>
    public ConcurrentQueue<StoredQueryRecord> Rivals { get; } = new();

    /// <summary>Gets every add attempted so far, in order, whether or not it stored the query.</summary>
    public IReadOnlyCollection<StoredQueryRecord> Adds => _adds;

    /// <summary>Gets how many gets were made.</summary>
    public int Gets => Volatile.Read(ref _gets);

    /// <summary>Gets how many lists were made.</summary>
    public int Lists => Volatile.Read(ref _lists);

    public async Task<bool> AddAsync(TenantId tenantId, StoredQueryRecord query, CancellationToken cancellationToken)
    {
        _adds.Enqueue(query);
        if (Rivals.TryDequeue(out StoredQueryRecord? rival))
        {
            (await _inner.AddAsync(tenantId, rival, cancellationToken)).ShouldBeTrue("A rival must be a name and version the tenant does not have yet.");
        }

        return await _inner.AddAsync(tenantId, query, cancellationToken);
    }

    public Task<StoredQueryRecord?> GetAsync(
        TenantId tenantId, QualifiedQueryName name, QueryVersionPattern version, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _gets);
        return _inner.GetAsync(tenantId, name, version, cancellationToken);
    }

    public Task<IReadOnlyList<StoredQueryRecord>> ListAsync(TenantId tenantId, string? namePattern, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _lists);
        return _inner.ListAsync(tenantId, namePattern, cancellationToken);
    }

    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        _inner.AddAsync(tenantId, templateRecord, cancellationToken);

    public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
        _inner.GetAsync(tenantId, templateId, cancellationToken);

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        _inner.ListSummariesAsync(tenantId, cancellationToken);
}
