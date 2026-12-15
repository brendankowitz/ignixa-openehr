// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Application.FhirIntegration;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Reads one window of a tenant's system-level history through <see cref="IFhirSourceClient"/>: the first page
/// (<see cref="FhirSyncWindow.FirstPageUri"/>), then every <c>next</c> page, and returns the window's usable entries
/// oldest first, or why it stopped. Holds no state; thread-safe.
/// </summary>
/// <remarks>
/// <para>
/// Pages. Each page is parsed with <see cref="JsonDocument"/> at depth 64 (its bytes are already bounded by the client)
/// only to check it is a Bundle of type <c>history</c>, enumerate its entries and find its first <c>link</c> whose
/// <c>relation</c> is <c>next</c>. A link whose <c>relation</c> or <c>url</c> is a string that cannot be decoded (an
/// escaped unpaired surrogate) stops the walk: it may be the next link, so it is never read as absent. A next link is followed only when it continues the tenant's system history
/// (<see cref="FhirSyncTenant.IsHistoryContinuation"/>: an absolute URL of the source's origin whose path, as written,
/// is exactly <c>{SourceBaseUrl}/_history</c>; only its query may differ), and only when every <c>_since</c> and
/// <c>_until</c> it carries is the window's own instant (<see cref="FhirSyncWindow.KeepsBounds"/>: a source that rewrites
/// the window stops the walk with <see cref="RewrittenWindow"/>; one that carries neither, an opaque continuation, is
/// followed, since every entry is checked against the window anyway); otherwise, or when the page is not JSON, not a history Bundle,
/// or the client fails (404 and 410 mean the source has no system history), the walk stops with a fixed reason. A window
/// with more pages than <see cref="FhirSyncTenant.MaxPagesPerRun"/> stops after that many pages, and one whose pages add
/// up to more than <see cref="FhirSyncTenant.MaxWindowBytes"/> stops at the page that exceeds it. A page with more
/// entries than <see cref="FhirSyncTenant.PageSize"/> stops the walk whatever <c>_count</c> its link asked for, so a run
/// holds at most <c>MaxPagesPerRun × PageSize</c> entries. A stopped walk returns
/// no entries: the run read part of the window only, so it must not advance the checkpoint.
/// </para>
/// <para>
/// Entries. An entry whose <c>response</c> reports a failure (a <c>status</c> that is not a 2xx code, or an
/// <c>outcome</c> with an error or fatal issue) stops the walk before its method is read: the source broke off the
/// window, so the pages read so far are not all of it. <c>POST</c>, <c>PUT</c> and <c>PATCH</c> are upserts: the identity is the resource's <c>resourceType</c> and
/// <c>id</c>, the version its <c>meta.versionId</c> (or, when absent, the version in <c>response.etag</c>, <c>W/"n"</c>),
/// the instant its <c>meta.lastUpdated</c> (or, when absent, <c>response.lastModified</c>). <c>DELETE</c> carries no
/// resource: the identity is <c>request.url</c> (<c>Type/id</c>, optionally <c>/_history/v</c>), the version
/// <c>response.etag</c>, the instant <c>response.lastModified</c>. An entry with another method, an upsert without a
/// resource, or one without a valid type name, FHIR id, version id or instant (with an offset) is skipped and counted
/// with a fixed reason: without a version it cannot be deduplicated by a receipt, without an instant it cannot be
/// ordered, and its ids would otherwise reach receipt keys and request URLs. An entry whose instant is outside the window
/// (<see cref="FhirSyncWindow.Contains"/>: the source's <c>_until</c> is inclusive, the window's end is not) is dropped
/// without being counted: the window it belongs to reads it. An entry's <c>fullUrl</c>, when present, must be exactly
/// <c>{SourceBaseUrl}/{type}/{id}</c> or <c>{SourceBaseUrl}/{type}/{id}/_history/{versionId}</c> of the identity read
/// above, or the same relative to the source's base URL, <c>{type}/{id}</c> or <c>{type}/{id}/_history/{versionId}</c>
/// (the history endpoint's base is the source's base URL; Ignixa FHIR writes <c>{type}/{id}</c>), compared ordinally (a
/// <c>fullUrl</c> that is not a string or cannot be decoded is none of them); otherwise the entry is still
/// returned, marked <see cref="FhirHistoryEntry.HasForeignFullUrl"/>, for the run to fail as an item (the walk goes on:
/// one foreign entry does not make the rest of the page unreadable). The resource is the exact UTF-8 bytes of
/// its JSON value in the page (the same text <see cref="JsonElement.GetRawText"/> gives, without transcoding); the host
/// interprets nothing of it beyond its identity, and the engine measures it again through its raw ingress bounds.
/// </para>
/// <para>
/// Order. A history page lists the newest version first, and later pages hold older versions; committing a resource's
/// versions newest first would leave an older version as the latest composition. So the whole window is held (its pages add up to at most
/// <c>MaxWindowBytes</c>, which bounds the entries' bytes) and its entries are sorted by instant, then by version id
/// (<see cref="FhirSourceVersion.CompareVersionIds"/>: as numbers when both are digits, digits before other ids,
/// otherwise ordinal), stably, so entries that tie keep page order.
/// </para>
/// </remarks>
internal sealed partial class FhirHistoryWalker
{
    public const string NotJson = "The FHIR source's history page is not JSON within the sync job's bounds.";
    public const string NotHistory = "The FHIR source's history page is not a history Bundle.";
    public const string BadNextLink = "The FHIR source's next link is not an absolute URL under its configured base URL.";
    public const string RewrittenWindow = "The FHIR source's next link changes the window's _since or _until.";
    public const string UndecodableLink = "A history page has a link whose relation or url is not a valid string.";
    public const string TooManyPages = "The history window has more pages than one run reads (MaxPagesPerRun).";
    public const string TooManyBytes = "The history window is larger than one run holds (MaxWindowBytes).";
    public const string TooManyEntries = "A history page has more entries than the sync job asks for (PageSize).";
    public const string NoHistory = "The FHIR source has no system history at its base URL.";
    public const string EntryFailed = "A history entry reports that the FHIR source failed, so the window cannot be read completely.";
    public const string SkipMethod = "A history entry is neither a create, an update nor a delete.";
    public const string SkipNoResource = "A history entry that creates or updates a resource carries no resource.";
    public const string SkipNoIdentity = "A history entry has no valid resource type and logical id.";
    public const string SkipNoVersion = "A history entry has no valid version id, so it cannot be deduplicated.";
    public const string SkipNoLastUpdated = "A history entry has no lastUpdated instant, so it cannot be ordered.";

    private const string HistoryPath = "_history";

    private static readonly JsonDocumentOptions PageJsonOptions = new() { MaxDepth = 64 };
    private static readonly Comparer<string> VersionOrder = Comparer<string>.Create(FhirSourceVersion.CompareVersionIds);

    private readonly IFhirSourceClient _client;

    public FhirHistoryWalker(IFhirSourceClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Reads every page of <paramref name="window"/> on the source of <paramref name="tenant"/>; an empty window reads nothing.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<FhirHistoryWalk> WalkAsync(FhirSyncTenant tenant, FhirSyncWindow window, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(window);
        if (window.IsEmpty)
        {
            return new FhirHistoryWalk.Completed([], 0, []);
        }

        List<FhirHistoryEntry> entries = [];
        List<string> skipped = [];
        Uri? next = window.FirstPageUri(tenant);
        int pages = 0;
        long bytes = 0;
        while (next is not null)
        {
            if (pages == tenant.MaxPagesPerRun)
            {
                return new FhirHistoryWalk.Stopped(TooManyPages, pages);
            }

            FhirSourceRead read = await _client.GetAsync(tenant.TenantId, next, cancellationToken).ConfigureAwait(false);
            pages++;
            if (read is FhirSourceRead.Succeeded { Body.Length: var length })
            {
                bytes += length;
                if (bytes > tenant.MaxWindowBytes)
                {
                    return new FhirHistoryWalk.Stopped(TooManyBytes, pages);
                }
            }
            Page page = read switch
            {
                FhirSourceRead.Succeeded succeeded => ReadPage(succeeded.Body, tenant, window, entries, skipped),
                FhirSourceRead.NotFound or FhirSourceRead.Gone => Page.Stop(NoHistory),
                FhirSourceRead.Failed failed => Page.Stop(failed.Reason),
                _ => throw new InvalidOperationException($"The FHIR source client returned an unknown outcome: {read.GetType().Name}."),
            };
            if (page.StopReason is { } reason)
            {
                return new FhirHistoryWalk.Stopped(reason, pages);
            }

            next = page.Next;
        }

        return new FhirHistoryWalk.Completed([.. entries.OrderBy(e => e.LastUpdated).ThenBy(e => e.VersionId, VersionOrder)], pages, skipped);
    }

    private static Page ReadPage(
        ReadOnlyMemory<byte> body, FhirSyncTenant tenant, FhirSyncWindow window, List<FhirHistoryEntry> entries, List<string> skipped)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, PageJsonOptions);
        }
        catch (JsonException)
        {
            // Malformed or too deep: the source's failure, reported with a fixed sentence (the message quotes the page).
            return Page.Stop(NotJson);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (String(root, "resourceType") != "Bundle"
                || String(root, "type") != "history"
                || !TryGetArray(root, "entry", out JsonElement? entryArray)
                || !TryGetArray(root, "link", out JsonElement? links))
            {
                return Page.Stop(NotHistory);
            }

            Uri? next = null;
            if (links is { } linkArray)
            {
                if (!TryFindNextLink(linkArray, out string? url))
                {
                    return Page.Stop(UndecodableLink);
                }

                if (url is not null && !tenant.IsHistoryContinuation(url, out next))
                {
                    return Page.Stop(BadNextLink);
                }

                if (next is not null && !window.KeepsBounds(next))
                {
                    return Page.Stop(RewrittenWindow);
                }
            }

            if (entryArray is { } array)
            {
                // The page's own _count, or a continuation link's, does not raise the cap: PageSize bounds every page.
                if (array.GetArrayLength() > tenant.PageSize)
                {
                    return Page.Stop(TooManyEntries);
                }

                foreach (JsonElement entry in array.EnumerateArray())
                {
                    if (ReportsFailure(Property(entry, "response")))
                    {
                        return Page.Stop(EntryFailed);
                    }

                    if (ReadEntry(entry, tenant.Source.SourceBaseUrl, out FhirHistoryEntry? read) is { } skip)
                    {
                        skipped.Add(skip);
                    }
                    else if (window.Contains(read!.LastUpdated))
                    {
                        entries.Add(read);
                    }
                }
            }

            return new Page(next, null);
        }
    }

    // An absent member is fine (null); a present one must be an array.
    private static bool TryGetArray(JsonElement element, string name, out JsonElement? array)
    {
        array = null;
        if (!element.TryGetProperty(name, out JsonElement value))
        {
            return true;
        }

        array = value;
        return value.ValueKind == JsonValueKind.Array;
    }

    // The first link whose relation is next (a next link without a string url is "" so it is refused, not ignored), or
    // null. False when any link's relation or url is a string that cannot be decoded: that relation may be the next link
    // and that url may be its continuation, so reading either as absent could report the window complete with pages
    // left unread.
    private static bool TryFindNextLink(JsonElement links, out string? next)
    {
        next = null;
        foreach (JsonElement link in links.EnumerateArray())
        {
            if (IsUndecodable(link, "relation") || IsUndecodable(link, "url"))
            {
                next = null;
                return false;
            }

            if (next is null && String(link, "relation") == "next")
            {
                next = String(link, "url") ?? string.Empty;
            }
        }

        return true;
    }

    private static bool IsUndecodable(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value && Decode(value) is null;

    // Ignixa FHIR can end a history Bundle part way with an entry whose response is an error (a status that is not 2xx,
    // or an OperationOutcome with an error or fatal issue) and no next link: the page then looks like the window's last
    // although history is left unread. A status that is present must be a 2xx code ("200", "201 Created"); one that is
    // not a string, or has no such code, is a failure too.
    private static bool ReportsFailure(JsonElement response)
    {
        if (Has(response, "status") && !IsSuccessStatus(String(response, "status")))
        {
            return true;
        }

        JsonElement issues = Property(Property(response, "outcome"), "issue");
        return issues.ValueKind == JsonValueKind.Array
            && issues.EnumerateArray().Any(issue => String(issue, "severity") is "error" or "fatal");
    }

    // A status whose leading code is 2xx: three digits, then the end or a space and the reason phrase.
    private static bool IsSuccessStatus(string? status) =>
        status is ['2', >= '0' and <= '9', >= '0' and <= '9'] or ['2', >= '0' and <= '9', >= '0' and <= '9', ' ', ..];

    // Returns the skip reason, or null with the entry read; sourceBaseUrl is the tenant's, the base of its fullUrl.
    private static string? ReadEntry(JsonElement entry, string sourceBaseUrl, out FhirHistoryEntry? read)
    {
        read = null;
        JsonElement request = Property(entry, "request");
        JsonElement response = Property(entry, "response");
        return String(request, "method") switch
        {
            "POST" or "PUT" or "PATCH" => ReadUpsert(entry, response, sourceBaseUrl, out read),
            "DELETE" => ReadDelete(entry, request, response, sourceBaseUrl, out read),
            _ => SkipMethod,
        };
    }

    // Whether the entry has a fullUrl that is not exactly the source's URL of the resource or of this version of it (a
    // fullUrl that is not a string, or cannot be decoded, is not). Relative, it resolves against the history endpoint's
    // base, which is the source's base URL, so "{type}/{id}" and "{type}/{id}/_history/{version}" are the source's own
    // (Ignixa FHIR writes the first). Absent, it says nothing, so the entry is not foreign.
    private static bool HasForeignFullUrl(JsonElement entry, string sourceBaseUrl, string type, string id, string version)
    {
        JsonElement fullUrl = Property(entry, "fullUrl");
        if (fullUrl.ValueKind == JsonValueKind.Undefined)
        {
            return false;
        }

        string resource = $"{type}/{id}";
        string versioned = $"{resource}/{HistoryPath}/{version}";
        return (fullUrl.ValueKind == JsonValueKind.String ? Decode(fullUrl) : null) is not { } url
            || !(string.Equals(url, resource, StringComparison.Ordinal)
                || string.Equals(url, versioned, StringComparison.Ordinal)
                || string.Equals(url, $"{sourceBaseUrl}/{resource}", StringComparison.Ordinal)
                || string.Equals(url, $"{sourceBaseUrl}/{versioned}", StringComparison.Ordinal));
    }

    private static string? ReadUpsert(JsonElement entry, JsonElement response, string sourceBaseUrl, out FhirHistoryEntry? read)
    {
        read = null;
        JsonElement resource = Property(entry, "resource");
        if (resource.ValueKind != JsonValueKind.Object)
        {
            return SkipNoResource;
        }

        if (String(resource, "resourceType") is not { } type || !IsTypeName(type) || String(resource, "id") is not { } id || !IsId(id))
        {
            return SkipNoIdentity;
        }

        JsonElement meta = Property(resource, "meta");
        string? version = Has(meta, "versionId") ? String(meta, "versionId") : EtagVersion(String(response, "etag"));
        if (version is null || !IsId(version))
        {
            return SkipNoVersion;
        }

        DateTimeOffset? lastUpdated = Has(meta, "lastUpdated") ? Instant(meta, "lastUpdated") : Instant(response, "lastModified");
        if (lastUpdated is not { } instant)
        {
            return SkipNoLastUpdated;
        }

        // The document is disposed with the page, so the resource's bytes are copied out.
        read = new FhirHistoryEntry(
            FhirHistoryOperation.Upsert,
            type,
            id,
            version,
            instant,
            JsonMarshal.GetRawUtf8Value(resource).ToArray(),
            HasForeignFullUrl(entry, sourceBaseUrl, type, id, version));
        return null;
    }

    private static string? ReadDelete(
        JsonElement entry, JsonElement request, JsonElement response, string sourceBaseUrl, out FhirHistoryEntry? read)
    {
        read = null;
        if (String(request, "url") is not { } url || !TryParseTypeAndId(url, out string type, out string id))
        {
            return SkipNoIdentity;
        }

        if (EtagVersion(String(response, "etag")) is not { } version || !IsId(version))
        {
            return SkipNoVersion;
        }

        if (Instant(response, "lastModified") is not { } instant)
        {
            return SkipNoLastUpdated;
        }

        read = new FhirHistoryEntry(
            FhirHistoryOperation.Delete,
            type,
            id,
            version,
            instant,
            ReadOnlyMemory<byte>.Empty,
            HasForeignFullUrl(entry, sourceBaseUrl, type, id, version));
        return null;
    }

    // Type/id, or Type/id/_history/version (the version is the etag's).
    private static bool TryParseTypeAndId(string url, out string type, out string id)
    {
        string[] segments = url.Split('/');
        (type, id) = segments.Length > 1 ? (segments[0], segments[1]) : (string.Empty, string.Empty);
        return (segments.Length == 2 || (segments.Length == 4 && segments[2] == HistoryPath))
            && IsTypeName(type)
            && IsId(id);
    }

    // W/"3" or "3" -> 3.
    private static string? EtagVersion(string? etag)
    {
        if (etag is null)
        {
            return null;
        }

        string tag = etag.StartsWith("W/", StringComparison.Ordinal) ? etag[2..] : etag;
        return tag is ['"', .. var inner, '"'] ? inner : null;
    }

    // A FHIR instant: seconds always, a fraction optionally, and always Z or an offset (one without would be read in this
    // machine's time zone).
    private static DateTimeOffset? Instant(JsonElement element, string name)
    {
        JsonElement value = Property(element, name);
        return value.ValueKind == JsonValueKind.String
            && Decode(value) is { } text
            && InstantPattern().IsMatch(text)
            && value.TryGetDateTimeOffset(out DateTimeOffset instant)
                ? instant
                : null;
    }

    // An absent member, or a member of something that is not an object, is Undefined.
    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : default;

    private static bool Has(JsonElement element, string name) => Property(element, name).ValueKind != JsonValueKind.Undefined;

    private static string? String(JsonElement element, string name)
    {
        JsonElement value = Property(element, name);
        return value.ValueKind == JsonValueKind.String ? Decode(value) : null;
    }

    // A JSON string, or null when it cannot be decoded: JSON's grammar allows an escaped unpaired surrogate ("\ud800"),
    // which a .NET string cannot hold, and GetString throws for it (its only failure on a string). Such a value is as
    // unusable as a missing one, so it takes the same fixed path; the exception's text is not kept.
    private static string? Decode(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsTypeName(string type) => TypeNamePattern().IsMatch(type);

    /// <summary>Whether <paramref name="id"/> is a FHIR id (the grammar of a logical id and of <c>meta.versionId</c>).</summary>
    internal static bool IsId(string id) => IdPattern().IsMatch(id);

    // A FHIR resource type name: an upper-case letter, then letters.
    [GeneratedRegex(@"\A[A-Z][A-Za-z]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TypeNamePattern();

    // The FHIR id datatype (also the grammar of meta.versionId): 1 to 64 of letters, digits, '-' and '.'.
    [GeneratedRegex(@"\A[A-Za-z0-9\-.]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]+)?(Z|[+\-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex InstantPattern();

    /// <summary>A page read: its next link, or why the walk stops.</summary>
    private readonly record struct Page(Uri? Next, string? StopReason)
    {
        public static Page Stop(string reason) => new(null, reason);
    }
}
