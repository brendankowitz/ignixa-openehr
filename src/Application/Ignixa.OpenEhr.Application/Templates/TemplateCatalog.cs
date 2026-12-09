// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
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
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly ConcurrentDictionary<(TenantId TenantId, string TemplateId), OperationalTemplate> _parsed = new();

    /// <summary>Gets the tenant's template with <paramref name="templateId"/>, or null when the tenant has none.</summary>
    /// <exception cref="OperationalTemplateParseException">
    /// The stored OPT does not parse. Upload parsed it, so this means the store holds XML the parser no longer accepts.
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
    /// the text is already decoded, so the encoding its XML declaration names is ignored. The parser reads bytes, so the
    /// text is given to it as UTF-8 with that encoding declaration blanked out (each of its characters but line breaks
    /// replaced by a space, so every line and position the parser reports is the text's own). Encoding is strict: an
    /// unpaired surrogate, which is no character and so cannot occur in XML, throws rather than being replaced, so the
    /// characters parsed are exactly the characters given.
    /// </summary>
    /// <exception cref="OperationalTemplateParseException">The text is not a syntactically valid OPT.</exception>
    /// <exception cref="EncoderFallbackException">The text has an unpaired surrogate.</exception>
    internal static OperationalTemplate Parse(string optXml)
    {
        using var stream = new MemoryStream(StrictUtf8.GetBytes(WithoutDeclaredEncoding(optXml)));
        return OperationalTemplateParser.Parse(stream);
    }

    private static string WithoutDeclaredEncoding(string optXml)
    {
        Group encoding = EncodingDeclaration().Match(optXml).Groups["encoding"];
        if (!encoding.Success)
        {
            return optXml;
        }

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

    // XML 1.0 [23] XMLDecl up to its [80] EncodingDecl, at the start of the text (after a byte order mark); S is
    // [ \t\r\n]. Whitespace may stand where the encoding was, before an SDDecl or "?>", so the blanked text is well
    // formed exactly when the original is (but for the encoding name, which a text reader ignores too).
    [GeneratedRegex(
        @"\A\uFEFF?<\?xml[ \t\r\n]+version[ \t\r\n]*=[ \t\r\n]*(?:""[^""]*""|'[^']*')(?<encoding>[ \t\r\n]+encoding[ \t\r\n]*=[ \t\r\n]*(?:""[^""]*""|'[^']*'))",
        RegexOptions.CultureInvariant)]
    private static partial Regex EncodingDeclaration();
}
