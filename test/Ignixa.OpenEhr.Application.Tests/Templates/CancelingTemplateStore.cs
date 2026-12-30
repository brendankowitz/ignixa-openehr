// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// Delegates to another store, but cancels <paramref name="source"/> right after a template is read: a deterministic
/// stand-in for a request aborted while its COMPOSITION is being validated, after the template lookup.
/// </summary>
public sealed class CancelingTemplateStore(ITemplateStore inner, CancellationTokenSource source) : ITemplateStore
{
    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        inner.AddAsync(tenantId, templateRecord, cancellationToken);

    public async Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        TemplateRecord? record = await inner.GetAsync(tenantId, templateId, cancellationToken);
        await source.CancelAsync();
        return record;
    }

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        inner.ListSummariesAsync(tenantId, cancellationToken);
}
