// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Templates;

/// <summary>An operational template as stored. <c>TemplateId</c> and <c>OptXml</c> are non-empty.</summary>
public sealed record TemplateRecord
{
    /// <summary>Initializes a new instance of the <see cref="TemplateRecord"/> class.</summary>
    /// <exception cref="ArgumentException"><paramref name="templateId"/> or <paramref name="optXml"/> is empty.</exception>
    public TemplateRecord(
        string templateId,
        string optXml,
        string? concept,
        string? archetypeId,
        DateTimeOffset createdTimestamp)
    {
        ArgumentException.ThrowIfNullOrEmpty(templateId);
        ArgumentException.ThrowIfNullOrEmpty(optXml);
        TemplateId = templateId;
        OptXml = optXml;
        Concept = concept;
        ArchetypeId = archetypeId;
        CreatedTimestamp = createdTimestamp;
    }

    /// <summary>Gets the template id; the key within a tenant, compared ordinally (trailing whitespace included).</summary>
    public string TemplateId { get; }

    /// <summary>
    /// Gets the OPT 1.4 XML as uploaded. Stores keep this text character for character (ordinal-equal on read-back):
    /// the XML declaration, a leading BOM (U+FEFF), line breaks, non-ASCII characters and surrogate pairs are all
    /// preserved. A SQL store must therefore use <c>nvarchar(max)</c>, not the <c>xml</c> type, which normalises
    /// the text and drops the declaration.
    /// </summary>
    public string OptXml { get; }

    /// <summary>Gets the template concept, if known.</summary>
    public string? Concept { get; }

    /// <summary>Gets the root archetype id, if known.</summary>
    public string? ArchetypeId { get; }

    /// <summary>
    /// Gets when the template was added: a whole millisecond (the upload handler truncates it, as commit times are), and
    /// stores keep millisecond precision, so a read returns what was added.
    /// </summary>
    public DateTimeOffset CreatedTimestamp { get; }
}
