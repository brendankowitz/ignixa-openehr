// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Handles <see cref="ListTemplatesQuery"/>: the tenant's templates in the store's ordinal template id order. When the
/// template store also implements <see cref="ITemplateSummaryStore"/>, the list is read from it and no OPT body is read;
/// otherwise the full records are listed and projected.
/// </summary>
/// <remarks>
/// The capability is found by a type check on the injected <see cref="ITemplateStore"/>, not by injecting the port
/// separately: the summaries must come from the same store (and state) as the records, and a separately registered port
/// could be a different instance. A store decorator therefore keeps the metadata-only listing only if it implements
/// <see cref="ITemplateSummaryStore"/> itself.
/// </remarks>
public sealed class ListTemplatesHandler(ITemplateStore templates)
    : IRequestHandler<ListTemplatesQuery, OpenEhrResult<IReadOnlyList<TemplateView>>>
{
    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));

    public async Task<OpenEhrResult<IReadOnlyList<TemplateView>>> HandleAsync(ListTemplatesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        IReadOnlyList<TemplateSummary> summaries = await ListSummariesAsync(request.TenantId, cancellationToken);
        return new OpenEhrResult<IReadOnlyList<TemplateView>>([.. summaries.Select(TemplateView.From)]);
    }

    private async Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        if (_templates is ITemplateSummaryStore summaries)
        {
            return await summaries.ListSummariesAsync(tenantId, cancellationToken);
        }

        IReadOnlyList<TemplateRecord> records = await _templates.ListAsync(tenantId, cancellationToken);
        return [.. records.Select(TemplateSummary.From)];
    }
}
