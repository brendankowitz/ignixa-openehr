// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Handles <see cref="GetTemplateQuery"/>. An unknown template id (compared ordinally) is
/// <see cref="OpenEhrProblem.NotFound"/>, whose message does not repeat the id.
/// </summary>
public sealed class GetTemplateHandler(ITemplateStore templates)
    : IRequestHandler<GetTemplateQuery, OpenEhrResult<TemplateDocument>>
{
    /// <summary>The message of the <see cref="OpenEhrProblem.NotFound"/> for a template id the tenant does not have.</summary>
    internal const string NoSuchTemplate = "The tenant has no template with this template id.";

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));

    public async Task<OpenEhrResult<TemplateDocument>> HandleAsync(GetTemplateQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.TemplateId);
        TemplateRecord? record = await _templates.GetAsync(request.TenantId, request.TemplateId, cancellationToken);
        return record is null
            ? new OpenEhrProblem.NotFound(NoSuchTemplate)
            : new TemplateDocument(TemplateView.From(record), record.OptXml);
    }
}
