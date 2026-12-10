// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Serialization;
using Ignixa.OpenEhr.Application.Templates;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// One item of the template list (ITS-REST 1.1.0 definition API, <c>TemplateMetadata</c>). Only real data is written:
/// a concept or archetype id the store did not record is omitted rather than invented.
/// </summary>
public sealed record TemplateListItem
{
    private TemplateListItem(string templateId, string? concept, string? archetypeId, string createdTimestamp)
    {
        TemplateId = templateId;
        Concept = concept;
        ArchetypeId = archetypeId;
        CreatedTimestamp = createdTimestamp;
    }

    /// <summary>Gets the template id.</summary>
    [JsonPropertyName("template_id")]
    public string TemplateId { get; }

    /// <summary>Gets the template's concept.</summary>
    [JsonPropertyName("concept")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Concept { get; }

    /// <summary>Gets the archetype id of the template's root.</summary>
    [JsonPropertyName("archetype_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ArchetypeId { get; }

    /// <summary>Gets when the template was provisioned, in UTC with milliseconds, as the spec's example writes it.</summary>
    [JsonPropertyName("created_timestamp")]
    public string CreatedTimestamp { get; }

    /// <summary>The list item of <paramref name="view"/>.</summary>
    public static TemplateListItem From(TemplateView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new TemplateListItem(
            view.TemplateId,
            view.Concept,
            view.ArchetypeId,
            view.CreatedTimestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
    }
}
