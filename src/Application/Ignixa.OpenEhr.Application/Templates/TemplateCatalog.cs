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
using CatalogEntry = System.Threading.Tasks.Task<Ignixa.OpenEhr.Application.Templates.CatalogTemplate?>;
using CatalogKey = (Ignixa.OpenEhr.Domain.TenantId TenantId, string TemplateId);

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// The provisioned operational templates of every tenant, parsed: each is read from the <see cref="ITemplateStore"/> on its
/// first use (or handed over, parsed, by the upload or replacement that stores the template, see <see cref="Warm"/>) and
/// cached by
/// tenant and template id (ordinal), so tenants never see each other's templates. Each entry holds the parse together
/// with the <see cref="TemplateRevision"/> of the very text it was parsed from (<see cref="GetWithRevisionAsync"/>), so a
/// writer states to the store the revision it validated against (<see cref="ContributionWrite.ExpectedTemplates"/>). A
/// template can be replaced or deleted (<see cref="ITemplateLifecycle"/>): the handlers that do so replace its entry
/// (<see cref="Warm"/>) or evict it (<see cref="Evict"/>) once the store has changed, in a way that respects the order the
/// store applied the changes in, and a writer whose commit finds the template changed since it read
/// the entry (<see cref="CommitResult.TemplateChanged"/>) evicts it and validates again, so a stale entry costs a retry,
/// never a composition stored against text it was not validated with. An unknown template is not cached, so one
/// provisioned later is found. Thread-safe. Concurrent lookups of one tenant's template that is not yet cached share
/// one load (one store read, one parse). A load that finds no template, or fails, is evicted as it completes, so the
/// next lookup reads the store again; the lookups already waiting on it get its result. It must share the template
/// store's lifetime and state (the module registers it as a single instance, like the store), since a cached entry is
/// answered without asking the store.
/// </summary>
/// <remarks>
/// <para>
/// The shared load reads the store without any caller's cancellation token: a caller's token ends only that caller's
/// wait (<see cref="OperationCanceledException"/>), never the load the other callers wait on, which runs to completion
/// (bounded by the store's own timeouts) and is cached for them and for later lookups. The load runs as its own
/// thread-pool work item, never inline on a caller's thread, so a caller's token ends its wait promptly even while a
/// store read that completes synchronously, or the parse, is still running.
/// </para>
/// <para>
/// The catalog holds at most <see cref="OpenEhrApplicationOptions.TemplateCatalogMaxEntries"/> templates (read when it is
/// constructed). An entry is held from the moment it has its template: its load has read the store and parsed, and holds
/// the entry and gives its waiters the template in one step, under the lock (the waiters resume after, on the thread
/// pool, never under the lock, and find it held; a lookup's wait never resumes on, or posts to, its caller's
/// synchronization context), or a change has published it (<see cref="Warm"/>). So every held entry has completed with its
/// template, and a load still reading or parsing is not held: it does not count toward the bound and is never evicted,
/// so lookups of it keep sharing it. Holding one template more evicts the
/// least recently used one, an entry being used when a lookup finds it, when its load gets its template, and when it is
/// published; the lookups already waiting on an evicted entry still get its template, and a later lookup
/// reads the store and parses again. The bookkeeping of use is guarded by a lock held only to update it, never across a
/// store read, a parse or a wait; lookups read the entries without it.
/// </para>
/// </remarks>
public sealed partial class TemplateCatalog(ITemplateStore templates, OpenEhrApplicationOptions options)
{
    private const char ByteOrderMark = '\uFEFF';

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly int _maxEntries = (options ?? throw new ArgumentNullException(nameof(options))).TemplateCatalogMaxEntries;
    private readonly ConcurrentDictionary<CatalogKey, CatalogEntry> _parsed = new();

    // The held entries (see the remarks), most recently used first, and each held key's node. Guarded by _recencyLock,
    // under which every change to a held entry of _parsed is also made (admission, warming, eviction), as is the
    // completion of a load with its template, so a key's node names exactly the entry _parsed holds for it, and, whenever
    // the lock is free, an entry of _parsed has completed with a template exactly when it is held. Entries not held
    // (loads still running) are added to _parsed without the lock, and a load that ends without a template removes its
    // own entry without it: neither is ever in the list.
    private readonly Lock _recencyLock = new();
    private readonly LinkedList<KeyValuePair<CatalogKey, CatalogEntry>> _recency = new();
    private readonly Dictionary<CatalogKey, LinkedListNode<KeyValuePair<CatalogKey, CatalogEntry>>> _recencyNodes = new();

    // How many evictions (Evict, and the one each Warm makes) the catalog has made, of any key: a change begun before the
    // latest one may be older than the change that evicted, so Warm does not publish it. Guarded by _recencyLock.
    private long _evictions;

    /// <summary>Gets the tenant's template with <paramref name="templateId"/>, or null when the tenant has none.</summary>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled before the template was available.
    /// </exception>
    /// <exception cref="StoredTemplateUnparseableException">
    /// The text the store holds for the template does not parse (it is not well-formed XML, not a valid OPT, or has an
    /// unpaired surrogate). Upload rejects such text, so this is a server fault. The failed load is not cached: the next
    /// lookup reads the store and parses again.
    /// </exception>
    public async Task<OperationalTemplate?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken) =>
        (await GetWithRevisionAsync(tenantId, templateId, cancellationToken).ConfigureAwait(false))?.Template;

    /// <summary>
    /// Gets the tenant's template with <paramref name="templateId"/> together with the revision of the stored text it was
    /// parsed from, or null when the tenant has none; otherwise as <see cref="GetAsync"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled before the template was available.
    /// </exception>
    /// <exception cref="StoredTemplateUnparseableException">The stored text does not parse (see <see cref="GetAsync"/>).</exception>
    internal async Task<CatalogTemplate?> GetWithRevisionAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        cancellationToken.ThrowIfCancellationRequested();
        CatalogKey key = (tenantId, templateId);
        if (!_parsed.TryGetValue(key, out CatalogEntry? entry))
        {
            // Only the lookup whose entry GetOrAdd keeps starts its load, so at most one load runs for the key at a time.
            // The load runs on the thread pool: run inline, a store read that completes synchronously (or a slow parse)
            // would hold this caller before it reached WaitAsync, where its token can end its wait. Its continuations
            // run asynchronously since the load completes the entry under _recencyLock (see LoadAsync).
            var load = new TaskCompletionSource<CatalogTemplate?>(TaskCreationOptions.RunContinuationsAsynchronously);
            entry = _parsed.GetOrAdd(key, load.Task);
            if (ReferenceEquals(entry, load.Task))
            {
                _ = Task.Run(() => LoadAsync(key, load), CancellationToken.None);
            }
        }

        // The entry is used however it was found: GetOrAdd keeps one another thread added (loaded or warmed) since the
        // key was looked up, which may be held.
        MarkUsed(key, entry);

        // Not resumed on the caller's synchronization context: the thread completing a load would call that context's
        // Post itself, under _recencyLock, whatever the entry's continuation options. The caller's own await of this
        // method still resumes on its context, posted when this method completes, on the thread pool, off the lock.
        return await entry.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Publishes <paramref name="template"/>, the parse (with its revision) of the text an upload or a replacement has just
    /// stored in the change <paramref name="change"/>, for the tenant: the key's entry, held or still loading (whose store
    /// read may have run before the change, and would answer the earlier text or none), is evicted, and the template is
    /// installed in its place so that a lookup made after the change returned finds it without reading the store and
    /// parsing again, unless the bound has evicted it meanwhile, in which case that lookup reads the store; it never
    /// answers that the template is unknown or the earlier text. It is installed only when no eviction, of any key, came
    /// after the change began: handlers can return in another order than the store applied their changes, and a newer
    /// change (a deletion, or another replacement) of the key evicts after it applied, so an eviction since the change
    /// began may be a newer change's, whose text this one must not cover. Then only the eviction is made, and the next
    /// lookup reads the store. Conversely, a newer change that evicts after this publication removes this entry. Either
    /// way no entry outlives a newer change, so the catalog never keeps an older text than the store's once the changes'
    /// handlers have returned. The lookups already waiting on a load evicted here still get its result, and that load
    /// holds nothing. The entry installed becomes the most recently used, which may evict the least recently used one (see
    /// the remarks).
    /// </summary>
    internal void Warm(TenantId tenantId, CatalogTemplate template, TemplateCatalogChange change)
    {
        ArgumentNullException.ThrowIfNull(template);
        CatalogKey key = (tenantId, template.Template.TemplateId);
        lock (_recencyLock)
        {
            bool newest = _evictions == change.Evictions;
            Remove(key);
            if (newest)
            {
                CatalogEntry warmed = Task.FromResult<CatalogTemplate?>(template);
                _parsed[key] = warmed;
                Hold(key, warmed);
            }
        }
    }

    /// <summary>
    /// Begins a change of the template store whose parse will be published by <see cref="Warm"/>: called before the store
    /// is changed (added to or replaced), so that any eviction after it, a newer change's, is known to <see cref="Warm"/>.
    /// </summary>
    internal TemplateCatalogChange BeginChange()
    {
        lock (_recencyLock)
        {
            return new(_evictions);
        }
    }

    /// <summary>
    /// Forgets the tenant's template <paramref name="templateId"/>, held or still loading, so the next lookup reads the
    /// store and parses again: called once the store has deleted it, and by a writer whose commit found it changed. The
    /// lookups already waiting on a load still get its result, and that load holds nothing when it completes. It counts as
    /// an eviction for every change begun before it (see <see cref="Warm"/>).
    /// </summary>
    internal void Evict(TenantId tenantId, string templateId)
    {
        ArgumentNullException.ThrowIfNull(templateId);
        lock (_recencyLock)
        {
            Remove((tenantId, templateId));
        }
    }

    /// <summary>
    /// Parses OPT 1.4 XML text within the parser's default size limit, as an XML reader over the text itself reads it:
    /// the text is already decoded, so the encoding its XML declaration names is ignored. What is validated is the text
    /// as given (and as stored), before it is parsed: that it has no unpaired surrogate, which is no character and so
    /// cannot occur in XML; that it is well-formed XML, read by a reader over the text with the parser's settings (no
    /// DTD, no external resource, the same size limit); that no element is nested deeper than the parser allows
    /// (<see cref="OperationalTemplateParser.MaxElementDepth"/>), checked while the text is read, at the first element
    /// past the limit; and that an encoding its declaration names is a well-formed encoding name, which a reader over
    /// text does not check. The parser checks the depth while it reads too, refusing the same element at the same
    /// position before it adds it to its document, so the check here is defence in depth: it ends this read at that
    /// element, as the parser would, rather than reading on and reporting a later defect of the text, and keeps the
    /// bound from depending on how the parser enforces it. A leading U+FEFF is a byte order mark, as the parser
    /// reads it, and not part of the document. The parser reads bytes, so it is then given the text as UTF-8 with the
    /// declaration's encoding blanked out (each of its characters but line breaks replaced by a space, so every line and
    /// position the parser reports is the text's own); the text being well-formed, the blanked text is the same document.
    /// </summary>
    /// <exception cref="EncoderFallbackException">The text has an unpaired surrogate.</exception>
    /// <exception cref="XmlException">
    /// The text is not well-formed XML, is longer than the parser's size limit, or nests an element deeper than
    /// <see cref="OperationalTemplateParser.MaxElementDepth"/> (a fixed message naming no element, with that element's
    /// line and position; a text that is also not well-formed after that element is reported there too).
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
            if (reader.NodeType == XmlNodeType.Element && reader.Depth + 1 > OperationalTemplateParser.MaxElementDepth)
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


    // The one load of a key: the store read (without any caller's token, see the remarks) and the parse, whose result it
    // gives the lookups waiting on its entry, load.Task. With a template, under _recencyLock, it holds the entry as the
    // most recently used, unless the key was evicted or published while it was loading (its entry is then no longer the
    // key's, so a read made before a change of the store is never held after it), then gives its waiters the template;
    // so no other holder of the lock sees its entry held and still
    // loading (none can evict it before its waiters have their template), and a waiter, resuming as soon as it is given
    // the template, finds it held. Without one, it first removes its own entry, by value so that a newer entry for the
    // key is never removed, then gives its waiters its result (null, or the failure), and the next lookup loads anew. It
    // never fails: a failure of the read or the parse is its waiters' result.
    private async Task LoadAsync(CatalogKey key, TaskCompletionSource<CatalogTemplate?> load)
    {
        Task<CatalogTemplate?> loaded = ReadAndParseAsync(key);
        await ((Task)loaded).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        CatalogTemplate? template = loaded.IsCompletedSuccessfully ? await loaded : null;
        if (template is not null)
        {
            lock (_recencyLock)
            {
                if (_parsed.TryGetValue(key, out CatalogEntry? current) && ReferenceEquals(current, load.Task))
                {
                    Hold(key, load.Task);
                }

                load.SetResult(template);
            }
        }
        else
        {
            _parsed.TryRemove(new KeyValuePair<CatalogKey, CatalogEntry>(key, load.Task));
            load.SetFromTask(loaded);
        }
    }

    // The parse and the revision are both taken from the one text this read returned (CatalogTemplate.Parse).
    private async Task<CatalogTemplate?> ReadAndParseAsync(CatalogKey key)
    {
        TemplateRecord? record = await _templates.GetAsync(key.TenantId, key.TemplateId, CancellationToken.None);
        return record is null ? null : ParseStored(key.TemplateId, record.OptXml);
    }

    // Under _recencyLock: the key's entry, held or still loading, is no longer in the catalog, and one more eviction has
    // been made. A load whose entry is removed holds nothing when it completes (LoadAsync checks its entry is current).
    private void Remove(CatalogKey key)
    {
        if (_recencyNodes.Remove(key, out LinkedListNode<KeyValuePair<CatalogKey, CatalogEntry>>? node))
        {
            _recency.Remove(node);
        }

        _parsed.TryRemove(key, out _);
        _evictions++;
    }

    // A lookup found the entry: if it is held (not a load still running), it becomes the most recently used. The key's
    // node is checked to name this entry, since it may have been evicted or replaced since the lookup found it.
    private void MarkUsed(CatalogKey key, CatalogEntry entry)
    {
        lock (_recencyLock)
        {
            if (_recencyNodes.TryGetValue(key, out LinkedListNode<KeyValuePair<CatalogKey, CatalogEntry>>? node)
                && ReferenceEquals(node.Value.Value, entry))
            {
                _recency.Remove(node);
                _recency.AddFirst(node);
            }
        }
    }

    // Under _recencyLock, with entry the one _parsed holds for key: makes it the key's held entry, the most recently used,
    // then evicts the least recently used held entries past the bound. The entry just held is first, and the bound is
    // positive, so it is never the one evicted. Each eviction removes exactly the evicted entry from _parsed; every other
    // held entry has its template (a load gives its waiters its own just after holding it), so no running load is ever
    // evicted.
    private void Hold(CatalogKey key, CatalogEntry entry)
    {
        if (_recencyNodes.TryGetValue(key, out LinkedListNode<KeyValuePair<CatalogKey, CatalogEntry>>? node))
        {
            _recency.Remove(node);
            node.Value = new(key, entry);
        }
        else
        {
            node = new(new(key, entry));
            _recencyNodes.Add(key, node);
        }

        _recency.AddFirst(node);
        while (_recencyNodes.Count > _maxEntries)
        {
            KeyValuePair<CatalogKey, CatalogEntry> evicted = _recency.Last!.Value;
            _recency.RemoveLast();
            _recencyNodes.Remove(evicted.Key);
            _parsed.TryRemove(evicted);
        }
    }

    // A stored text's parse. A failure is reported by its position alone, with the template's id for the server's log: the
    // reader's and parser's reasons, and so the exceptions carrying them, quote the OPT (see StoredTemplateUnparseableException).
    private static CatalogTemplate ParseStored(string templateId, string optXml)
    {
        try
        {
            return CatalogTemplate.Parse(optXml);
        }
        catch (OperationalTemplateParseException ex)
        {
            throw new StoredTemplateUnparseableException(templateId, ex.LineNumber, ex.LinePosition);
        }
        catch (XmlException ex)
        {
            throw new StoredTemplateUnparseableException(templateId, ex.LineNumber, ex.LinePosition);
        }
        catch (EncoderFallbackException)
        {
            throw new StoredTemplateUnparseableException(templateId, 0, 0);
        }
    }
}
