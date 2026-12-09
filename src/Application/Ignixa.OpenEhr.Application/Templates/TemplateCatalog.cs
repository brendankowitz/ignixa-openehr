// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The provisioned operational templates of every tenant, parsed: each is read from the <see cref="ITemplateStore"/> on its
/// first use and cached by tenant and template id (ordinal), so tenants never see each other's templates. A provisioned
/// template never changes and is never removed, so a cached entry never goes stale; an unknown template is not cached, so
/// one provisioned later is found. Thread-safe. It must share the template store's lifetime and state (the module
/// registers it as a single instance, like the store), since a cached entry is answered without asking the store.
/// </summary>
public sealed partial class TemplateCatalog(ITemplateStore templates)
{
    private const char ByteOrderMark = '\uFEFF';

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly ConcurrentDictionary<(TenantId TenantId, string TemplateId), OperationalTemplate> _parsed = new();

    /// <summary>Gets the tenant's template with <paramref name="templateId"/>, or null when the tenant has none.</summary>
    /// <exception cref="OperationalTemplateParseException">
    /// The stored OPT does not parse. Upload parsed it, so this means the store holds XML the parser no longer accepts.
    /// </exception>
    /// <exception cref="XmlException">
    /// The stored OPT is not well-formed XML. Upload rejects such text, so this means the store holds text it never
    /// accepted.
    /// </exception>
    /// <exception cref="EncoderFallbackException">
    /// The stored OPT has an unpaired surrogate. Upload rejects such text, so this means the store holds text it never
    /// accepted.
    /// </exception>
    public async Task<OperationalTemplate?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        if (_parsed.TryGetValue((tenantId, templateId), out OperationalTemplate? cached))
        {
            return cached;
        }

        TemplateRecord? record = await _templates.GetAsync(tenantId, templateId, cancellationToken);
        return record is null ? null : _parsed.GetOrAdd((tenantId, templateId), Parse(record.OptXml));
    }

    /// <summary>
    /// Parses OPT 1.4 XML text within the parser's default size limit, as an XML reader over the text itself reads it:
    /// the text is already decoded, so the encoding its XML declaration names is ignored. What is validated is the text
    /// as given (and as stored), before it is parsed: that it has no unpaired surrogate, which is no character and so
    /// cannot occur in XML; that it is well-formed XML, read by a reader over the text with the parser's settings (no
    /// DTD, no external resource, the same size limit); and that an encoding its declaration names is a well-formed
    /// encoding name, which a reader over text does not check. A leading U+FEFF is a byte order mark, as the parser
    /// reads it, and not part of the document. The parser reads bytes, so it is then given the text as UTF-8 with the
    /// declaration's encoding blanked out (each of its characters but line breaks replaced by a space, so every line and
    /// position the parser reports is the text's own); the text being well-formed, the blanked text is the same document.
    /// </summary>
    /// <exception cref="EncoderFallbackException">The text has an unpaired surrogate.</exception>
    /// <exception cref="XmlException">The text is not well-formed XML, or is longer than the parser's size limit.</exception>
    /// <exception cref="OperationalTemplateParseException">The text is not a syntactically valid OPT.</exception>
    internal static OperationalTemplate Parse(string optXml)
    {
        _ = StrictUtf8.GetByteCount(optXml);
        CheckWellFormed(optXml);
        Match declaration = EncodingDeclaration().Match(optXml);
        if (declaration.Success && !EncodingName().IsMatch(declaration.Groups["name"].Value))
        {
            (int line, int position) = PositionOf(optXml, declaration.Groups["name"].Index);
            throw new XmlException("The XML declaration's encoding name is not well-formed.", null, line, position);
        }

        using var stream = new MemoryStream(StrictUtf8.GetBytes(declaration.Success ? Blanked(optXml, declaration.Groups["encoding"]) : optXml));
        return OperationalTemplateParser.Parse(stream);
    }

    private static void CheckWellFormed(string optXml)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = OperationalTemplateParser.DefaultMaxCharactersInDocument,
        };
        using var text = new StringReader(optXml);
        if (text.Peek() == ByteOrderMark)
        {
            _ = text.Read();
        }

        using var reader = XmlReader.Create(text, settings);
        while (reader.Read())
        {
        }
    }

    private static string Blanked(string optXml, Group encoding)
    {
        char[] text = optXml.ToCharArray();
        for (int i = encoding.Index; i < encoding.Index + encoding.Length; i++)
        {
            if (text[i] is not ('\r' or '\n'))
            {
                text[i] = ' ';
            }
        }

        return new string(text);
    }

    // The 1-based line and position of text[index] as an XML reader counts them: "\r\n", "\r" and "\n" each end a line,
    // and a leading byte order mark is not counted.
    private static (int Line, int Position) PositionOf(string text, int index)
    {
        int line = 1;
        int lineStart = text.Length > 0 && text[0] == ByteOrderMark ? 1 : 0;
        for (int i = lineStart; i < index; i++)
        {
            if (text[i] == '\n' || (text[i] == '\r' && (i + 1 == text.Length || text[i + 1] != '\n')))
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, index - lineStart + 1);
    }

    // XML 1.0 [23] XMLDecl up to its [80] EncodingDecl, at the start of the text (after a byte order mark); S is
    // [ \t\r\n]. It is matched only in text already checked well-formed, where whitespace may stand in place of the
    // EncodingDecl (before an SDDecl or "?>"), so the blanked text is the same document but for the encoding name.
    [GeneratedRegex(
        @"\A\uFEFF?<\?xml[ \t\r\n]+version[ \t\r\n]*=[ \t\r\n]*(?:""[^""]*""|'[^']*')(?<encoding>[ \t\r\n]+encoding[ \t\r\n]*=[ \t\r\n]*(?:""(?<name>[^""]*)""|'(?<name>[^']*)'))",
        RegexOptions.CultureInvariant)]
    private static partial Regex EncodingDeclaration();

    // XML 1.0 [81] EncName.
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9._-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex EncodingName();
}
