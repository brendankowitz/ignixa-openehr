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
/// Delegates to another store, but serves another text for a template id a test revised, or no template for one it
/// removed, as a store whose template changed since a composition was written would. Only reads are affected.
/// Thread-safe.
/// </summary>
public sealed class RevisingTemplateStore(ITemplateStore inner) : ITemplateStore
{
    private readonly ConcurrentDictionary<string, string?> _revised = new(StringComparer.Ordinal);

    /// <summary>Serves <paramref name="optXml"/> as the text of <paramref name="templateId"/>, or no template when null.</summary>
    public void Revise(string templateId, string? optXml) => _revised[templateId] = optXml;

    public Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken) =>
        inner.AddAsync(tenantId, templateRecord, cancellationToken);

    public async Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        TemplateRecord? stored = await inner.GetAsync(tenantId, templateId, cancellationToken);
        if (stored is null || !_revised.TryGetValue(templateId, out string? optXml))
        {
            return stored;
        }

        return optXml is null
            ? null
            : new TemplateRecord(stored.TemplateId, optXml, stored.Concept, stored.ArchetypeId, stored.CreatedTimestamp);
    }

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken) =>
        inner.ListSummariesAsync(tenantId, cancellationToken);
}
