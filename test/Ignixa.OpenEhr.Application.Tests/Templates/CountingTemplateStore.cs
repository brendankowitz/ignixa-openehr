// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>Delegates to another store and records every template read, by tenant and template id. Thread-safe.</summary>
public sealed class CountingTemplateStore(ITemplateStore inner) : ITemplateStore
{
    private readonly ConcurrentQueue<(TenantId TenantId, string TemplateId)> _reads = new();

    /// <summary>Gets every read so far, in the order they began.</summary>
    public IReadOnlyCollection<(TenantId TenantId, string TemplateId)> Reads => _reads;

    /// <summary>Returns how many reads, in any tenant, asked for <paramref name="templateId"/>.</summary>
    public int ReadsOf(string templateId) => _reads.Count(read => read.TemplateId == templateId);

    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        inner.AddAsync(tenantId, templateRecord, cancellationToken);

    public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        _reads.Enqueue((tenantId, templateId));
        return inner.GetAsync(tenantId, templateId, cancellationToken);
    }

    public Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        inner.ListAsync(tenantId, cancellationToken);
}
