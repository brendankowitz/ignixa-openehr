// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Lists the tenant's templates ordered by template id, ordinally (<c>GET /definition/template/adl1.4</c>), as ITS-REST
/// template metadata, optionally filtered and paged (see <see cref="ListTemplatesHandler"/>).
/// </summary>
public sealed record ListTemplatesQuery(TenantId TenantId) : IRequest<OpenEhrResult<IReadOnlyList<TemplateView>>>
{
    /// <summary>
    /// Gets the ITS-REST <c>template_id</c> filter: a pattern where <c>*</c> matches any run of characters (none included),
    /// matched against the whole template id, ordinally; null for none (an empty pattern matches only an empty value, so no template id).
    /// </summary>
    public string? TemplateIdPattern { get; init; }

    /// <summary>
    /// Gets the ITS-REST <c>concept</c> filter, a pattern as <see cref="TemplateIdPattern"/> matched against the whole
    /// concept; a template without a concept never matches it. Null for none (an empty pattern matches only an empty concept).
    /// </summary>
    public string? ConceptPattern { get; init; }

    /// <summary>Gets how many matching templates to skip, in template id order. Default 0.</summary>
    public int Offset { get; init; }

    /// <summary>Gets the most templates to list after <see cref="Offset"/>, or null for all.</summary>
    public int? Fetch { get; init; }
}
