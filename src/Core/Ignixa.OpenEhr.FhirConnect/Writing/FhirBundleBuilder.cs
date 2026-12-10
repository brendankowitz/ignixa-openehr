// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Builds the collection Bundle a conversion returns. Entries keep the order they were added in. A caller-supplied
/// logical id overrides the resource <c>id</c> and a caller-supplied absolute URI becomes the entry's <c>fullUrl</c>.
/// Omitting the id override preserves the resource id; supplying an invalid override omits it.
/// Inline entries are written through their own <see cref="FhirTargetWriter"/>: a reference
/// mapping whose FHIR path is <c>Bundle.entry.resource</c> (the blood pressure parent model) adds its resource this way.
/// </summary>
/// <remarks>
/// Data problems never throw: an invalid logical id or fullUrl is dropped with an issue (a fullUrl must be an absolute,
/// whitespace-free, version-independent URI, a well-formed urn:uuid or urn:oid, unique in the Bundle, and when RESTful
/// end in the final resource type and id), and when the resource already
/// has another id the caller's logical id wins with a warning at the entry's origin. Not thread-safe; one builder per
/// conversion.
/// </remarks>
public sealed partial class FhirBundleBuilder
{
    private readonly ICollection<FhirConnectIssue> _issues;
    private readonly List<BundleEntry> _entries = [];
    private List<(string? Type, string? Id, string? FullUrl)>? _rejected;
    private bool _built;
    private bool _withheld;

    /// <param name="issues">Receives the issues of this builder and of its inline entries' writers. The caller owns it.</param>
    public FhirBundleBuilder(ICollection<FhirConnectIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        _issues = issues;
    }

    /// <summary>Returns the <c>urn:uuid:</c> fullUrl of a logical id that is a UUID (lower-case, hyphenated).</summary>
    /// <exception cref="ArgumentException"><paramref name="logicalId"/> is not a hyphenated UUID.</exception>
    [SuppressMessage("Design", "CA1055:URI-like return values should not be strings", Justification = "A fullUrl is FHIR JSON uri text, written as a string like every other FHIR uri.")]
    public static string UuidFullUrl(string logicalId)
    {
        ArgumentNullException.ThrowIfNull(logicalId);
        if (!Guid.TryParseExact(logicalId, "D", out var uuid))
        {
            throw new ArgumentException("The logical id is not a hyphenated UUID.", nameof(logicalId));
        }

        return "urn:uuid:" + uuid.ToString("D");
    }

    /// <summary>
    /// Adds a built resource as the next entry; it is copied, so later changes by the caller do not show.
    /// A resource with duplicate members at its root or malformed version metadata is omitted with an issue.
    /// </summary>
    /// <param name="resource">The resource; it must carry <c>resourceType</c>.</param>
    /// <param name="origin">Positions issues about this entry.</param>
    /// <param name="logicalId">The resource id to set, matching <c>[A-Za-z0-9\-\.]{1,64}</c>; null for none.</param>
    /// <param name="fullUrl">The entry fullUrl, an absolute URI; null for none.</param>
    /// <exception cref="ArgumentException">The resource has no <c>resourceType</c>.</exception>
    public void AddEntry(JsonObject resource, FhirWriteOrigin origin, string? logicalId = null, string? fullUrl = null)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(origin);
        EnsureOpen();
        JsonNode? type;
        try
        {
            type = resource["resourceType"];
        }
        catch (ArgumentException)
        {
            // JsonObject materializes its member dictionary on first lookup and rejects duplicate names.
            // JsonElement can still enumerate the original top-level fields without choosing a duplicate.
            var raw = JsonSerializer.SerializeToElement(resource);
            var fields = raw.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).ToArray();
            var types = fields.Where(p => p.NameEquals("resourceType")).Select(p => p.Value.GetString()).Distinct().DefaultIfEmpty();
            string?[] ids = logicalId is null ? [.. fields.Where(p => p.NameEquals("id")).Select(p => p.Value.GetString()).Distinct().DefaultIfEmpty()] : [logicalId];
            foreach (var t in types)
            {
                foreach (var id in ids)
                {
                    (_rejected ??= []).Add((t, id, fullUrl));
                }
            }

            ReportInvalidEntry("the resource has duplicate members", "Bundle.entry.resource", origin);
            return;
        }

        if (type is not JsonValue typeValue || !typeValue.TryGetValue<string>(out var resourceType))
        {
            throw new ArgumentException("The resource has no resourceType.", nameof(resource));
        }

        var copy = (JsonObject)resource.DeepClone();
        var assignedId = ValidLogicalId(logicalId, origin, resourceType);
        if (logicalId is not null && assignedId is null)
        {
            copy.Remove("id");
            copy.Remove("_id");
        }

        _entries.Add(new BundleEntry(copy, null, origin, assignedId, ValidFullUrl(fullUrl, origin)));
    }

    /// <summary>
    /// Adds an entry whose resource is written through the returned writer and built with the Bundle; it is left out
    /// when nothing is written to it. Returns null, with a fatal issue, for an unknown resource type.
    /// </summary>
    /// <param name="resourceType">The resource type.</param>
    /// <param name="origin">The mapping that creates the entry; positions issues about it.</param>
    /// <param name="logicalId">The resource id to set, matching <c>[A-Za-z0-9\-\.]{1,64}</c>; it wins over an id the mapping writes.</param>
    /// <param name="fullUrl">The entry fullUrl, an absolute URI; null for none.</param>
    public FhirTargetWriter? AddInlineEntry(string resourceType, FhirWriteOrigin origin, string? logicalId = null, string? fullUrl = null) =>
        AddInlineEntry(resourceType, origin, logicalId, fullUrl, allowMappedId: logicalId is null);

    // Unlike the standalone API's optional override, a missing engine identity is a host decision: no id.
    internal FhirTargetWriter? AddEngineEntry(string resourceType, FhirWriteOrigin origin, string? logicalId, string? fullUrl) =>
        AddInlineEntry(resourceType, origin, logicalId, fullUrl, allowMappedId: false);

    private FhirTargetWriter? AddInlineEntry(string resourceType, FhirWriteOrigin origin, string? logicalId, string? fullUrl, bool allowMappedId)
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(origin);
        EnsureOpen();
        var writer = FhirTargetWriter.CreateResource(resourceType, origin, _issues);
        if (writer is not null)
        {
            var assignedId = ValidLogicalId(logicalId, origin, resourceType);
            _entries.Add(new BundleEntry(null, writer, origin, assignedId, ValidFullUrl(fullUrl, origin), OmitResourceId: !allowMappedId && assignedId is null));
        }
        else
        {
            (_rejected ??= []).Add((resourceType, logicalId, fullUrl));
        }

        return writer;
    }

    /// <summary>Builds the Bundle (and every inline entry's resource). The builder cannot be used afterwards.</summary>
    public JsonObject Build()
    {
        EnsureOpen();
        _built = true;
        var bundle = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection" };
        if (_withheld)
        {
            return bundle;
        }

        var integrity = new BundleReferenceIntegrity(_issues);
        foreach (var (type, id, fullUrl) in _rejected ?? [])
        {
            // These entries were rejected before normal identity validation. An invalid id is not an alias.
            integrity.Add(type, id is not null && FhirIdPattern().IsMatch(id) ? id : null, fullUrl);
        }

        List<(BundleEntry Entry, BundleReferenceIntegrity.Entry State, string? Version)> ready = [];
        foreach (var entry in _entries)
        {
            if (entry.OmitResourceId)
            {
                entry.Inline!.OmitMappedId();
            }

            var type = entry.Inline?.ResourceType ?? (string)entry.Resource!["resourceType"]!;
            var id = entry.LogicalId ?? (entry.Inline is { } writer
                ? writer.Root.Node.ChildrenOf("id").FirstOrDefault(n => n.Populated)?.Value?.GetValue<string>()
                : LocalReferenceIntegrity.StringField(entry.Resource!, "id"));
            var state = integrity.Add(type, id, entry.FullUrl?.Text);
            var resource = entry.Resource ?? entry.Inline!.Build(state);
            if (resource is null || (entry.Inline is not null && resource.Count == 1))
            {
                continue;
            }

            if (!TryReadVersionId(resource, out var versionId))
            {
                ReportInvalidEntry("the resource has malformed version metadata", "Bundle.entry.resource.meta", entry.Origin);
                continue;
            }

            if (entry.Resource is not null)
            {
                // Inline writers have already checked their final output with per-write origins.
                try
                {
                    if (!LocalReferenceIntegrity.CheckSupplied(resource, type, entry.Origin, _issues, state))
                    {
                        continue;
                    }
                }
                catch (ArgumentException)
                {
                    ReportInvalidEntry("the resource has duplicate members", "Bundle.entry.resource", entry.Origin);
                    continue;
                }
            }

            state.Resource = resource;
            ready.Add((entry, state, versionId));
        }

        integrity.Prune();
        var entries = new JsonArray();
        HashSet<(string FullUrl, string? VersionId)> fullUrls = [];
        foreach (var (entry, state, versionId) in ready)
        {
            if (state.Resource is not { } resource)
            {
                continue;
            }

            var final = entry.LogicalId is null ? resource : WithId(resource, entry.LogicalId, entry.Origin);
            var fullUrl = entry.FullUrl;
            if (fullUrl is not null && !NamesResource(fullUrl.Parsed, final))
            {
                ReportFullUrl(WriteFailure.Conflict("the RESTful fullUrl does not name the entry's resource type and id, so the entry gets no fullUrl"), entry.Origin);
                fullUrl = null;
            }

            // R4 bdl-7: fullUrl is unique per resource version, so entries with distinct meta.versionId may share it.
            if (fullUrl is not null && !fullUrls.Add((fullUrl.Text, versionId)))
            {
                ReportFullUrl(WriteFailure.Conflict("another entry already has this fullUrl and version, and fullUrls must be unique per version, so this entry gets no fullUrl"), entry.Origin);
                fullUrl = null;
            }

            var json = new JsonObject();
            if (fullUrl is not null)
            {
                json["fullUrl"] = fullUrl.Text;
            }

            json["resource"] = final;
            entries.Add(json);
        }

        if (entries.Count > 0)
        {
            bundle["entry"] = entries;
        }

        return bundle;
    }

    internal void Withhold(FhirWriteOrigin origin, string path)
    {
        if (!_withheld)
        {
            _withheld = true;
            _issues.Add(WriteFailure.ResourceWithheld.ToIssue(FhirConnectIssueSeverity.Warning, origin, path));
        }
    }

    [GeneratedRegex(@"\A[A-Za-z0-9\-\.]{1,64}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex FhirIdPattern();

    [GeneratedRegex(@"\A(?i:urn:uuid:)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex UuidUrnPattern();

    [GeneratedRegex(@"\A(?i:urn:oid:)[0-2](\.(0|[1-9][0-9]*))+\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex OidUrnPattern();

    /// <summary>The <c>{ResourceType}/{id}</c> tail of a RESTful URL's path.</summary>
    [GeneratedRegex(@"/(?<type>[A-Z][A-Za-z]+)/(?<id>[A-Za-z0-9\-\.]{1,64})\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RestfulTailPattern();

    /// <summary>
    /// Returns whether a fullUrl fits the resource: an http(s) URL ending in <c>{ResourceType}/{id}</c> (a RESTful URL)
    /// must name the resource's final type and id; other URLs (urn:uuid, urn:oid, non-RESTful) name nothing to check.
    /// The URL is parsed: the scheme is compared without case and only the path (not query or fragment) is read.
    /// </summary>
    private static bool NamesResource(Uri fullUrl, JsonObject resource)
    {
        if (fullUrl.Scheme != Uri.UriSchemeHttp && fullUrl.Scheme != Uri.UriSchemeHttps)
        {
            return true;
        }

        var tail = RestfulTailPattern().Match(fullUrl.AbsolutePath);
        if (!tail.Success || !R4Schema.IsConcreteResource(tail.Groups["type"].Value))
        {
            return true;
        }

        return tail.Groups["type"].Value == resource["resourceType"]?.GetValue<string>()
            && resource["id"] is JsonValue id && id.TryGetValue<string>(out var text) && text == tail.Groups["id"].Value;
    }

    private static bool TryReadVersionId(JsonObject resource, out string? versionId)
    {
        versionId = null;
        if (!resource.TryGetPropertyValue("meta", out var node))
        {
            return true;
        }

        if (node is not JsonObject meta)
        {
            return false;
        }

        JsonNode? version;
        try
        {
            if (!meta.TryGetPropertyValue("versionId", out version))
            {
                return true;
            }
        }
        catch (ArgumentException)
        {
            // Duplicate members in lazy metadata are not the same as an absent version.
            return false;
        }

        return version is JsonValue value && value.TryGetValue<string>(out versionId) && FhirIdPattern().IsMatch(versionId);
    }

    private void ReportInvalidEntry(string problem, string path, FhirWriteOrigin origin) =>
        _issues.Add(WriteFailure.Schema($"{problem}, so this entry is omitted").ToIssue(FhirConnectIssueSeverity.Warning, origin, path));

    private static string? FullUrlProblem(Uri uri)
    {
        var path = uri.AbsolutePath;
        if (path.Contains("/_history/", StringComparison.Ordinal))
        {
            return "is version-specific (/_history/), but a fullUrl must be version-independent";
        }

        if (uri.Scheme != "urn")
        {
            return null;
        }

        // The scheme and namespace are case-insensitive, not the R4 lexical form of the identifier.
        return path.StartsWith("uuid:", StringComparison.OrdinalIgnoreCase) && !UuidUrnPattern().IsMatch(uri.OriginalString) ? "is not a valid urn:uuid (lower-case hyphenated UUID)"
            : path.StartsWith("oid:", StringComparison.OrdinalIgnoreCase) && !OidUrnPattern().IsMatch(uri.OriginalString) ? "is not a valid urn:oid"
            : null;
    }

    private string? ValidLogicalId(string? logicalId, FhirWriteOrigin origin, string resourceType)
    {
        if (logicalId is null || FhirIdPattern().IsMatch(logicalId))
        {
            return logicalId;
        }

        _issues.Add(WriteFailure.InvalidValue("the logical id is not a valid FHIR id ([A-Za-z0-9-.]{1,64}), so the entry gets no id").ToIssue(FhirConnectIssueSeverity.Warning, origin, resourceType + ".id"));
        return null;
    }

    private BundleFullUrl? ValidFullUrl(string? fullUrl, FhirWriteOrigin origin)
    {
        if (fullUrl is null)
        {
            return null;
        }

        var parsed = BundleFullUrl.Parse(fullUrl);
        var problem = parsed is null ? "is not a well-formed absolute URI as written" : FullUrlProblem(parsed.Parsed);
        if (problem is null)
        {
            return parsed;
        }

        ReportFullUrl(WriteFailure.InvalidValue($"the fullUrl {problem}, so the entry gets no fullUrl"), origin);
        return null;
    }

    private void ReportFullUrl(WriteFailure failure, FhirWriteOrigin origin) =>
        _issues.Add(failure.ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry.fullUrl"));

    /// <summary>Returns the resource with <paramref name="id"/> right after <c>resourceType</c>; a different existing id is replaced with a warning.</summary>
    private JsonObject WithId(JsonObject resource, string id, FhirWriteOrigin origin)
    {
        var resourceType = resource["resourceType"]!.GetValue<string>();
        if (resource["id"] is { } existing && !(existing is JsonValue value && value.TryGetValue<string>(out var text) && text == id))
        {
            _issues.Add(WriteFailure.Conflict("the resource carries an id other than the entry's logical id; the logical id is used")
                .ToIssue(FhirConnectIssueSeverity.Warning, origin, resourceType + ".id"));
        }

        var result = new JsonObject();
        foreach (var (key, property) in resource)
        {
            if (key == "id")
            {
                continue;
            }

            result[key] = property?.DeepClone();
            if (key == "resourceType")
            {
                result["id"] = id;
            }
        }

        return result;
    }

    private void EnsureOpen()
    {
        if (_built)
        {
            throw new InvalidOperationException("The Bundle was built; the builder cannot be used any more.");
        }
    }
}
