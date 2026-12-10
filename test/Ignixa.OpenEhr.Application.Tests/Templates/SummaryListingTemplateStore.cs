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
/// A template store with the <see cref="ITemplateSummaryStore"/> port that lists <paramref name="summaries"/> for any
/// tenant and records each summary listing's tenant and token. Listing the full records counts the call and throws, so a
/// caller that reads OPT bodies when it could list summaries fails; the other <see cref="ITemplateStore"/> methods throw.
/// Thread-safe.
/// </summary>
public sealed class SummaryListingTemplateStore(IReadOnlyList<TemplateSummary> summaries) : ITemplateStore, ITemplateSummaryStore
{
    private readonly ConcurrentQueue<(TenantId TenantId, CancellationToken Token)> _summaryListings = new();
    private int _recordListings;

    /// <summary>Gets every summary listing so far, in the order they began.</summary>
    public IReadOnlyCollection<(TenantId TenantId, CancellationToken Token)> SummaryListings => _summaryListings;

    /// <summary>Gets how many times the full records were listed.</summary>
    public int RecordListings => Volatile.Read(ref _recordListings);

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        _summaryListings.Enqueue((tenantId, cancellationToken));
        return Task.FromResult(summaries);
    }

    public Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _recordListings);
        throw new InvalidOperationException("The full records were listed although the store lists summaries.");
    }

    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
