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
/// first use (or handed over, parsed, by <see cref="UploadTemplateHandler"/> when it stores the template, see
/// <see cref="Warm"/>) and cached by
/// tenant and template id (ordinal), so tenants never see each other's templates. A provisioned
/// template never changes and is never removed, so a cached entry never goes stale; an unknown template is not cached, so
/// one provisioned later is found. Thread-safe. Concurrent lookups of one tenant's template that is not yet cached share
/// one load (one store read, one parse). A load that finds no template, or fails, is evicted as it completes, so the
/// next lookup reads the store again; the lookups already waiting on it get its result. It must share the template
/// store's lifetime and state (the module registers it as a single instance, like the store), since a cached entry is
/// answered without asking the store.
/// </summary>
/// <remarks>
/// The shared load reads the store without any caller's cancellation token: a caller's token ends only that caller's
/// wait (<see cref="OperationCanceledException"/>), never the load the other callers wait on, which runs to completion
/// (bounded by the store's own timeouts) and is cached for them and for later lookups. The load runs as its own
/// thread-pool work item, never inline on a caller's thread, so a caller's token ends its wait promptly even while a
/// store read that completes synchronously, or the parse, is still running.
/// </remarks>
public sealed partial class TemplateCatalog(ITemplateStore templates)
{
    /// <summary>
    /// The deepest element nesting the parser accepts, the root element being at depth 1: Core's own limit
    /// (<c>ParseScope.MaxElementDepth</c>, internal to Core), restated here because the parser checks it only after
    /// loading the whole document. The two must stay equal; the provisioning tests compare this check with the parser's.
    /// </summary>
    internal const int MaxElementDepth = 512;

    private const char ByteOrderMark = '\uFEFF';

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly ConcurrentDictionary<(TenantId TenantId, string TemplateId), Lazy<Task<OperationalTemplate?>>> _parsed = new();

    /// <summary>Gets the tenant's template with <paramref name="templateId"/>, or null when the tenant has none.</summary>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled before the template was available.
    /// </exception>
    /// <exception cref="StoredTemplateUnparseableException">
    /// The text the store holds for the template does not parse (it is not well-formed XML, not a valid OPT, or has an
    /// unpaired surrogate). Upload rejects such text, so this is a server fault. The failed load is not cached: the next
    /// lookup reads the store and parses again.
    /// </exception>
    public async Task<OperationalTemplate?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        cancellationToken.ThrowIfCancellationRequested();
        (TenantId, string) key = (tenantId, templateId);
        if (!_parsed.TryGetValue(key, out Lazy<Task<OperationalTemplate?>>? entry))
        {
            // Only the entry GetOrAdd keeps is ever evaluated, so at most one load runs for the key at a time. The load
            // needs its own entry to evict exactly that one. The factory only starts the load on the thread pool and
            // publishes its task: run inline, a store read that completes synchronously (or a slow parse) would run
            // under the lazy's lock, holding every caller of the key, including this one, before it reached WaitAsync,
            // where its token can end its wait.
            Lazy<Task<OperationalTemplate?>>? created = null;
            created = new(() => Task.Run(() => LoadAsync(key, created!), CancellationToken.None), LazyThreadSafetyMode.ExecutionAndPublication);
            entry = _parsed.GetOrAdd(key, created);
        }

        return await entry.Value.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Caches <paramref name="template"/>, which upload has just parsed from the text it stored, for the tenant, so that
    /// every lookup made after the upload returned finds it without reading the store and parsing again. An entry the key
    /// already has is kept only when it has completed with a template: an upload of a taken id is refused, so that
    /// template was parsed from this same stored text. Any other entry is replaced: one not yet started, one still
    /// loading (its store read may have run before the upload stored the text, and would answer that the template is
    /// unknown), or one that completed without a template or failed. The lookups already waiting on a replaced entry
    /// still get its result, and its load's eviction removes only that entry, never this one.
    /// </summary>
    internal void Warm(TenantId tenantId, OperationalTemplate template)
    {
        var warmed = new Lazy<Task<OperationalTemplate?>>(Task.FromResult<OperationalTemplate?>(template));
        _ = _parsed.AddOrUpdate((tenantId, template.TemplateId), warmed, (_, existing) => HoldsTemplate(existing) ? existing : warmed);
    }

    /// <summary>
    /// Parses OPT 1.4 XML text within the parser's default size limit, as an XML reader over the text itself reads it:
    /// the text is already decoded, so the encoding its XML declaration names is ignored. What is validated is the text
    /// as given (and as stored), before it is parsed: that it has no unpaired surrogate, which is no character and so
    /// cannot occur in XML; that it is well-formed XML, read by a reader over the text with the parser's settings (no
    /// DTD, no external resource, the same size limit); that no element is nested deeper than the parser allows
    /// (<see cref="MaxElementDepth"/>), checked while the text is read, at the first element past the limit, since the
    /// parser loads the whole document, at a cost that grows with the square of its depth, before it checks the depth
    /// itself; and that an encoding its declaration names is a well-formed encoding name, which a reader over text does
    /// not check. A leading U+FEFF is a byte order mark, as the parser
    /// reads it, and not part of the document. The parser reads bytes, so it is then given the text as UTF-8 with the
    /// declaration's encoding blanked out (each of its characters but line breaks replaced by a space, so every line and
    /// position the parser reports is the text's own); the text being well-formed, the blanked text is the same document.
    /// </summary>
    /// <exception cref="EncoderFallbackException">The text has an unpaired surrogate.</exception>
    /// <exception cref="XmlException">
    /// The text is not well-formed XML, is longer than the parser's size limit, or nests an element deeper than
    /// <see cref="MaxElementDepth"/> (a fixed message naming no element, with that element's line and position; a text
    /// that is also not well-formed after that element is reported there too).
    /// </exception>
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
            // The reader's depth of an element is its number of enclosing elements, so the root is at reader depth 0 and
            // at the parser's depth 1.
            if (reader.NodeType == XmlNodeType.Element && reader.Depth + 1 > MaxElementDepth)
            {
                (int line, int position) = reader is IXmlLineInfo info ? (info.LineNumber, info.LinePosition) : (0, 0);
                throw new XmlException("The document nests elements deeper than the parser allows.", null, line, position);
            }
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

    // Whether the entry has completed with a template. An entry whose lazy has not run is not evaluated here: running it
    // would start a load.
    private static bool HoldsTemplate(Lazy<Task<OperationalTemplate?>> entry) =>
        entry.IsValueCreated && entry.Value.IsCompletedSuccessfully && entry.Value.Result is not null;

    // The one load of a key: the store read (without any caller's token, see the remarks) and the parse. Unless it
    // yields a template, it removes its own entry, by value so that a newer entry for the key is never removed; the
    // lookups already waiting on it still get its result (null or the exception), and the next lookup loads anew.
    private async Task<OperationalTemplate?> LoadAsync(
        (TenantId TenantId, string TemplateId) key, Lazy<Task<OperationalTemplate?>> entry)
    {
        OperationalTemplate? template = null;
        try
        {
            TemplateRecord? record = await _templates.GetAsync(key.TenantId, key.TemplateId, CancellationToken.None);
            template = record is null ? null : ParseStored(record.OptXml);
            return template;
        }
        finally
        {
            if (template is null)
            {
                _parsed.TryRemove(new KeyValuePair<(TenantId, string), Lazy<Task<OperationalTemplate?>>>(key, entry));
            }
        }
    }

    // A stored text's parse. A failure is reported by its position alone: the reader's and parser's reasons, and so the
    // exceptions carrying them, quote the OPT (see StoredTemplateUnparseableException).
    private static OperationalTemplate ParseStored(string optXml)
    {
        try
        {
            return Parse(optXml);
        }
        catch (OperationalTemplateParseException ex)
        {
            throw new StoredTemplateUnparseableException(ex.LineNumber, ex.LinePosition);
        }
        catch (XmlException ex)
        {
            throw new StoredTemplateUnparseableException(ex.LineNumber, ex.LinePosition);
        }
        catch (EncoderFallbackException)
        {
            throw new StoredTemplateUnparseableException(0, 0);
        }
    }
}
