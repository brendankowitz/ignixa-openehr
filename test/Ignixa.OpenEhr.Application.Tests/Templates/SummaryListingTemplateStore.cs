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
/// A template store that lists <paramref name="summaries"/> for any tenant and records each listing's tenant and token;
/// the other <see cref="ITemplateStore"/> methods throw, so a listing that reads an OPT body fails. Thread-safe.
/// </summary>
public sealed class SummaryListingTemplateStore(IReadOnlyList<TemplateSummary> summaries) : ITemplateStore
{
    private readonly ConcurrentQueue<(TenantId TenantId, CancellationToken Token)> _summaryListings = new();

    /// <summary>Gets every summary listing so far, in the order they began.</summary>
    public IReadOnlyCollection<(TenantId TenantId, CancellationToken Token)> SummaryListings => _summaryListings;

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        _summaryListings.Enqueue((tenantId, cancellationToken));
        return Task.FromResult(summaries);
    }

    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
