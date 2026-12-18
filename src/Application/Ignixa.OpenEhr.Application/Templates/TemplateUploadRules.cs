// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text;
using System.Xml;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Everything <see cref="UploadTemplateHandler"/> checks of an OPT before it stores it (see that handler for the rules),
/// without storing anything, so that the FHIR integration's bootstrap can check every OPT of a tenant before it
/// provisions any.
/// </summary>
internal static class TemplateUploadRules
{
    private const string TemplateIdNotAPathSegment = "The template id cannot be used as a single URL path segment.";
    private const string TemplateIdTooLong = "The template id is longer than the server accepts.";

    /// <summary>Parses <paramref name="optXml"/> as upload does and checks the template it names.</summary>
    /// <returns>
    /// The template with the revision of <paramref name="optXml"/>, or <see cref="OpenEhrProblem.Invalid"/> with fixed
    /// messages that never quote the document.
    /// </returns>
    public static OpenEhrResult<CatalogTemplate> Check(string optXml, OpenEhrApplicationOptions options)
    {
        CatalogTemplate parsed;
        try
        {
            parsed = CatalogTemplate.Parse(optXml);
        }
        catch (OperationalTemplateParseException ex)
        {
            // The parser's reason quotes the document (element names, rejected values), and an OPT is submitted data, so
            // only the position is reported; it is 0 when the reader has none (no root element, or over the size limit).
            return NotAnOpt(ex.LineNumber, ex.LinePosition);
        }
        catch (XmlException ex)
        {
            // Not well-formed XML; the reader's reason quotes the document too.
            return NotAnOpt(ex.LineNumber, ex.LinePosition);
        }
        catch (EncoderFallbackException)
        {
            return new OpenEhrProblem.Invalid(["The template is not a valid OPT 1.4 document: it has an unpaired surrogate, which is not a character."]);
        }

        OperationalTemplate template = parsed.Template;

        // A template stored under an id the get route cannot address would be listed but never readable. The id is
        // submitted data, so the message does not quote it.
        if (!TemplateIdPathSegment.CanRoundTrip(template.TemplateId))
        {
            return new OpenEhrProblem.Invalid([TemplateIdNotAPathSegment]);
        }

        // The same option bounds the get route's template_id segment, so no template is stored that the route refuses. The
        // parser has rejected an unpaired surrogate, so the id is valid UTF-16 and counting its bytes cannot throw.
        if (Encoding.UTF8.GetByteCount(template.TemplateId) > options.TemplateIdMaxUtf8Bytes)
        {
            return new OpenEhrProblem.Invalid([TemplateIdTooLong]);
        }

        // The parser rejects a blank template id; a blank concept is left to the caller (CNF counts it invalid).
        if (string.IsNullOrWhiteSpace(template.Concept))
        {
            return new OpenEhrProblem.Invalid(["The template's concept is blank."]);
        }

        return parsed;
    }

    private static OpenEhrProblem.Invalid NotAnOpt(int lineNumber, int linePosition) => new([lineNumber > 0
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"The template is not a valid OPT 1.4 document (line {lineNumber}, position {linePosition}).")
        : "The template is not a valid OPT 1.4 document."]);
}
