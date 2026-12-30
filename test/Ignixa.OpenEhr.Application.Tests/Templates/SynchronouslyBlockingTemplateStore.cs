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
/// Delegates to another store, but each template read blocks its calling thread, without returning a task, until
/// <see cref="Release"/> is set: a stand-in for a store whose read completes synchronously and slowly, or for a slow
/// parse. <see cref="Entered"/> is set once a read is blocked. The caller owns both events. Thread-safe.
/// </summary>
public sealed class SynchronouslyBlockingTemplateStore(ITemplateStore inner, ManualResetEventSlim entered, ManualResetEventSlim release)
    : ITemplateStore
{
    private readonly ConcurrentQueue<(TenantId TenantId, string TemplateId)> _reads = new();
    private readonly ConcurrentQueue<int> _readingThreads = new();

    /// <summary>Gets every read so far, in the order they began.</summary>
    public IReadOnlyCollection<(TenantId TenantId, string TemplateId)> Reads => _reads;

    /// <summary>Gets the managed thread id of the thread that called each read so far, in the order they began.</summary>
    public IReadOnlyCollection<int> ReadingThreads => _readingThreads;

    /// <summary>Gets the event set once a read is blocked.</summary>
    public ManualResetEventSlim Entered => entered;

    /// <summary>Gets the event that lets every blocked read go on.</summary>
    public ManualResetEventSlim Release => release;

    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        inner.AddAsync(tenantId, templateRecord, cancellationToken);

    // Deliberately synchronous: the thread that called GetAsync is held until Release is set.
    public Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        _reads.Enqueue((tenantId, templateId));
        _readingThreads.Enqueue(Environment.CurrentManagedThreadId);
        entered.Set();
        release.Wait(CancellationToken.None);
        return inner.GetAsync(tenantId, templateId, cancellationToken);
    }

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        inner.ListSummariesAsync(tenantId, cancellationToken);
}
