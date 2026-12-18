// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// A template as the <see cref="TemplateCatalog"/> holds it: its parse and the <see cref="TemplateRevision"/> of the stored
/// text it was parsed from, so a writer states the revision of exactly the text it validated against. Both are taken from
/// one text when it is built (<see cref="Parse"/>), so no instance pairs a parse with another text's revision.
/// </summary>
internal sealed class CatalogTemplate
{
    private CatalogTemplate(OperationalTemplate template, TemplateRevision revision)
    {
        Template = template;
        Revision = revision;
    }

    /// <summary>Gets the parse of the text.</summary>
    public OperationalTemplate Template { get; }

    /// <summary>Gets the revision of the same text.</summary>
    public TemplateRevision Revision { get; }

    /// <summary>Parses <paramref name="optXml"/> (<see cref="TemplateCatalog.Parse"/>) and takes its revision.</summary>
    /// <exception cref="System.Text.EncoderFallbackException">The text has an unpaired surrogate.</exception>
    /// <exception cref="System.Xml.XmlException">The text is not well-formed XML (see <see cref="TemplateCatalog.Parse"/>).</exception>
    /// <exception cref="OperationalTemplateParseException">The text is not a syntactically valid OPT.</exception>
    public static CatalogTemplate Parse(string optXml)
    {
        // The parse runs first: it refuses an unpaired surrogate, so the revision, which cannot encode one, never fails.
        OperationalTemplate template = TemplateCatalog.Parse(optXml);
        return new(template, TemplateRevision.Of(optXml));
    }
}