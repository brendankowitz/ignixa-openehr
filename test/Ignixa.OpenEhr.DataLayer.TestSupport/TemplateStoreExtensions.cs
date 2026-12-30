// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>Reads of a template store that only tests need.</summary>
public static class TemplateStoreExtensions
{
    /// <summary>
    /// Gets the full record of every template the store lists, in the listing's order; fails when a listed template has no
    /// record or its summary is not its record's.
    /// </summary>
    public static async Task<IReadOnlyList<TemplateRecord>> ListRecordsAsync(
        this ITemplateStore templates, TenantId tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templates);
        List<TemplateRecord> records = [];
        foreach (TemplateSummary summary in await templates.ListSummariesAsync(tenantId, cancellationToken))
        {
            TemplateRecord record = (await templates.GetAsync(tenantId, summary.TemplateId, cancellationToken)).ShouldNotBeNull();
            TemplateSummary.From(record).ShouldBe(summary);
            records.Add(record);
        }

        return records;
    }
}
