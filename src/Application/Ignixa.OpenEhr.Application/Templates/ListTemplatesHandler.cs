// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>Handles <see cref="ListTemplatesQuery"/>: the tenant's templates in the store's ordinal template id order.</summary>
public sealed class ListTemplatesHandler(ITemplateStore templates)
    : IRequestHandler<ListTemplatesQuery, OpenEhrResult<IReadOnlyList<TemplateView>>>
{
    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));

    public async Task<OpenEhrResult<IReadOnlyList<TemplateView>>> HandleAsync(ListTemplatesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        IReadOnlyList<TemplateRecord> records = await _templates.ListAsync(request.TenantId, cancellationToken);
        return new OpenEhrResult<IReadOnlyList<TemplateView>>([.. records.Select(TemplateView.From)]);
    }
}
