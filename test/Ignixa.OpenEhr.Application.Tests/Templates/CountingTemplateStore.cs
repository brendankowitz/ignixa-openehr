// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// Delegates to another store and records every template read and every add, by tenant and template id. A read can be
/// held until <see cref="Gate"/> completes, or until a tenant's own gate completes (<see cref="HoldReads"/>), and made
/// to fail once (<see cref="FailNextRead"/>). Thread-safe.
/// </summary>
public sealed class CountingTemplateStore(ITemplateStore inner) : ITemplateStore
{
    private readonly ConcurrentQueue<(TenantId TenantId, string TemplateId)> _reads = new();
    private readonly ConcurrentQueue<(TenantId TenantId, string TemplateId)> _adds = new();
    private readonly ConcurrentDictionary<TenantId, Task> _tenantGates = new();
    private Exception? _nextFailure;

    /// <summary>Gets every read so far, in the order they began.</summary>
    public IReadOnlyCollection<(TenantId TenantId, string TemplateId)> Reads => _reads;

    /// <summary>Gets every add so far, in the order they began, whether or not the inner store stored the template.</summary>
    public IReadOnlyCollection<(TenantId TenantId, string TemplateId)> Adds => _adds;

    /// <summary>
    /// Gets or sets a task each read waits for (with the reader's token) after it is recorded and before it reads the
    /// inner store, or null to read at once.
    /// </summary>
    public Task? Gate { get; set; }

    /// <summary>Returns how many reads, in any tenant, asked for <paramref name="templateId"/>.</summary>
    public int ReadsOf(string templateId) => _reads.Count(read => read.TemplateId == templateId);

    /// <summary>Returns how many reads asked for a template of <paramref name="tenantId"/>.</summary>
    public int ReadsIn(TenantId tenantId) => _reads.Count(read => read.TenantId == tenantId);

    /// <summary>
    /// Makes every later read of <paramref name="tenantId"/>'s templates wait for <paramref name="gate"/> (with the
    /// reader's token) after it is recorded, before <see cref="Gate"/> and before it reads the inner store.
    /// </summary>
    public void HoldReads(TenantId tenantId, Task gate) => _tenantGates[tenantId] = gate;

    /// <summary>Makes the next read, and only that one, fail with <paramref name="failure"/> after it is recorded.</summary>
    public void FailNextRead(Exception failure) => Volatile.Write(ref _nextFailure, failure);

    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateRecord);
        _adds.Enqueue((tenantId, templateRecord.TemplateId));
        return inner.AddAsync(tenantId, templateRecord, cancellationToken);
    }

    public async Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        _reads.Enqueue((tenantId, templateId));
        if (Interlocked.Exchange(ref _nextFailure, null) is { } failure)
        {
            throw failure;
        }

        if (_tenantGates.TryGetValue(tenantId, out Task? tenantGate))
        {
            await tenantGate.WaitAsync(cancellationToken);
        }

        if (Gate is { } gate)
        {
            await gate.WaitAsync(cancellationToken);
        }

        return await inner.GetAsync(tenantId, templateId, cancellationToken);
    }

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        inner.ListSummariesAsync(tenantId, cancellationToken);
}
