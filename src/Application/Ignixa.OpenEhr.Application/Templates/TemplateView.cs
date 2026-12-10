// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// A provisioned operational template's metadata, as listed, and as the upload handler returns it; the upload's HTTP
/// response body is chosen by the Api from <c>Prefer</c> (see <see cref="OpenEhrProblem"/>), not this record.
/// </summary>
/// <param name="TemplateId">The template id, unique and compared ordinally within the tenant.</param>
/// <param name="Concept">The template's concept; null only for a template stored without one.</param>
/// <param name="ArchetypeId">The archetype id of the template's root (a COMPOSITION archetype); null when not recorded.</param>
/// <param name="CreatedTimestamp">When the template was provisioned.</param>
public sealed record TemplateView(string TemplateId, string? Concept, string? ArchetypeId, DateTimeOffset CreatedTimestamp)
{
    internal static TemplateView From(TemplateSummary summary) =>
        new(summary.TemplateId, summary.Concept, summary.ArchetypeId, summary.CreatedTimestamp);

    internal static TemplateView From(TemplateRecord record) => From(TemplateSummary.From(record));
}
