// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>
/// A stored operational template's metadata: a <see cref="TemplateRecord"/> without its OPT body. <c>TemplateId</c> is
/// non-empty.
/// </summary>
public sealed record TemplateSummary
{
    /// <summary>Initializes a new instance of the <see cref="TemplateSummary"/> class.</summary>
    /// <exception cref="ArgumentException"><paramref name="templateId"/> is empty.</exception>
    public TemplateSummary(string templateId, string? concept, string? archetypeId, DateTimeOffset createdTimestamp)
    {
        ArgumentException.ThrowIfNullOrEmpty(templateId);
        TemplateId = templateId;
        Concept = concept;
        ArchetypeId = archetypeId;
        CreatedTimestamp = createdTimestamp;
    }

    /// <summary>Gets the template id; the key within a tenant, compared ordinally (trailing whitespace included).</summary>
    public string TemplateId { get; }

    /// <summary>Gets the template concept, if known.</summary>
    public string? Concept { get; }

    /// <summary>Gets the root archetype id, if known.</summary>
    public string? ArchetypeId { get; }

    /// <summary>Gets when the template was added, as <see cref="TemplateRecord.CreatedTimestamp"/>.</summary>
    public DateTimeOffset CreatedTimestamp { get; }

    /// <summary>Returns the metadata of <paramref name="record"/>: every field except <see cref="TemplateRecord.OptXml"/>.</summary>
    public static TemplateSummary From(TemplateRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new(record.TemplateId, record.Concept, record.ArchetypeId, record.CreatedTimestamp);
    }
}
