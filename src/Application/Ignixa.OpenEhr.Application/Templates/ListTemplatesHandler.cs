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
/// Handles <see cref="ListTemplatesQuery"/>: the tenant's templates in the store's ordinal template id order, those the
/// query's patterns select (<see cref="ListTemplatesQuery.TemplateIdPattern"/> and
/// <see cref="ListTemplatesQuery.ConceptPattern"/>: <c>*</c> wildcards, the whole value, ordinal; a template without a
/// concept never matches a concept pattern; a null pattern selects all, and an empty one only an empty value), then the page of them
/// <see cref="ListTemplatesQuery.Offset"/> and <see cref="ListTemplatesQuery.Fetch"/> name. A negative offset or fetch is
/// <see cref="OpenEhrProblem.Invalid"/>, before the store is read. No OPT body is read.
/// </summary>
public sealed class ListTemplatesHandler(ITemplateStore templates)
    : IRequestHandler<ListTemplatesQuery, OpenEhrResult<IReadOnlyList<TemplateView>>>
{
    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));

    public async Task<OpenEhrResult<IReadOnlyList<TemplateView>>> HandleAsync(ListTemplatesQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Offset < 0 || request.Fetch < 0)
        {
            return new OpenEhrProblem.Invalid(["offset and fetch must not be negative."]);
        }

        IReadOnlyList<TemplateSummary> summaries = await _templates.ListSummariesAsync(request.TenantId, cancellationToken);
        IEnumerable<TemplateSummary> selected = summaries
            .Where(summary => Selects(request.TemplateIdPattern, summary.TemplateId) && Selects(request.ConceptPattern, summary.Concept))
            .Skip(request.Offset);
        if (request.Fetch is { } fetch)
        {
            selected = selected.Take(fetch);
        }

        return new OpenEhrResult<IReadOnlyList<TemplateView>>([.. selected.Select(TemplateView.From)]);
    }

    private static bool Selects(string? pattern, string? value) =>
        pattern is null || (value is not null && TemplatePattern.Matches(pattern, value));
}
