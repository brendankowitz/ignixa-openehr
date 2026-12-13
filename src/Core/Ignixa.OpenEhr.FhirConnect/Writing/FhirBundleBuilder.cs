// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;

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
/// whitespace-free, version-independent URI, a well-formed urn:uuid or urn:oid, unique in the Bundle per version in any equivalent spelling, and when RESTful
/// end in the final resource type and id), and when the resource already
/// has another id the caller's logical id wins with a warning at the entry's origin. Not thread-safe; one builder per
/// conversion.
/// </remarks>
public sealed class FhirBundleBuilder
{
    private readonly ICollection<FhirConnectIssue> _issues;
    private readonly List<BundleEntry> _entries = [];
    private List<(string? Type, string? Id, string? FullUrl, FhirWriteOrigin Origin)>? _rejected;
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
    /// A resource with duplicate members at its root or malformed version metadata is omitted with an issue, as is one
    /// nesting more JSON objects and arrays than a Bundle entry may (<see cref="FhirTargetWriter.MaxJsonContainers"/> in all)
    /// or larger than 16 MiB of UTF-8 JSON as System.Text.Json writes it.
    /// </summary>
    /// <remarks>
    /// The builder's own work on the entry is bounded by those limits: it writes the resource into a sink that stops at
    /// the first one before reading it, and a node parsed by the caller but not yet expanded is written from its parsed
    /// form. Parsing, and expanding a node before calling, are the caller's work: bound untrusted input before parsing it.
    /// </remarks>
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
        if (SuppliedWireCheck.Unfit(resource) is { } refusal)
        {
            RefuseUnfit(resource, origin, logicalId, fullUrl, refusal);
            return;
        }

        var copy = new SuppliedResourceProjection(origin, _issues).CopyResource(resource);
        JsonNode? type;
        try
        {
            type = copy["resourceType"];
        }
        catch (ArgumentException)
        {
            // JsonObject materializes its member dictionary on first lookup and rejects duplicate names.
            // JsonElement can still enumerate the original top-level fields without choosing a duplicate.
            var raw = JsonSerializer.SerializeToElement(copy);
            if (BundleReferenceIntegrity.OmittedClaims(raw, logicalId, fullUrl) is not { } claims)
            {
                _withheld = true;
                _issues.Add(BundleReferenceIntegrity.ExcessClaimsIssue(origin));
                return;
            }

            (_rejected ??= []).AddRange(claims.Select(claim => (claim.Type, claim.Id, claim.FullUrl, origin)));
            ReportInvalidEntry("the resource has duplicate members", "Bundle.entry.resource", origin);
            return;
        }

        if (type is not JsonValue typeValue || !typeValue.TryGetValue<string>(out var resourceType))
        {
            throw new ArgumentException("The resource has no resourceType.", nameof(resource));
        }

        var assignedId = ValidLogicalId(logicalId, origin, resourceType);
        if (logicalId is not null && assignedId is null)
        {
            copy.Remove("id");
            copy.Remove("_id");
        }

        _entries.Add(new BundleEntry(copy, null, origin, assignedId, BundleFullUrl.Validate(fullUrl, origin, _issues)));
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
            _entries.Add(new BundleEntry(null, writer, origin, assignedId, BundleFullUrl.Validate(fullUrl, origin, _issues), OmitResourceId: !allowMappedId && assignedId is null));
        }
        else
        {
            (_rejected ??= []).Add((resourceType, logicalId, fullUrl, origin));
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
        foreach (var (type, id, fullUrl, origin) in _rejected ?? [])
        {
            if (!integrity.TryCharge(origin))
            {
                break; // Withheld whole: no further cleanup claim is needed or registered.
            }

            // These entries were rejected before normal identity validation. An invalid id is not an alias.
            integrity.RegisterOmitted(type, id, fullUrl);
        }

        List<(BundleEntry Entry, BundleReferenceIntegrity.Entry State)> ready = [];
        foreach (var entry in _entries)
        {
            if (!integrity.TryCharge(entry.Origin))
            {
                break; // Withheld whole: admitting the remaining entries would publish nothing.
            }

            if (entry.OmitResourceId)
            {
                entry.Inline!.OmitMappedId();
            }

            var type = entry.Inline?.ResourceType ?? (string)entry.Resource!["resourceType"]!;
            var id = entry.LogicalId ?? (entry.Inline is { } writer
                ? writer.Root.Node.ChildrenOf("id").FirstOrDefault(n => n.Populated)?.Value?.GetValue<string>()
                : LocalReferenceIntegrity.StringField(entry.Resource!, "id"));
            var state = integrity.Register(type, id, entry.FullUrl);
            var resource = entry.Resource ?? entry.Inline!.Build(state);
            if (resource is null || (entry.Inline is not null && resource.Count == 1))
            {
                continue;
            }

            if (!MemberAdmission.AdmitMember(resource, entry.Origin, _issues, state,
                entry.Resource is null ? null : () => LocalReferenceIntegrity.CheckSupplied(resource, type, entry.Origin, _issues, state), entry.LogicalId))
            {
                continue;
            }

            ready.Add((entry, state));
        }

        if (!integrity.CanPublish)
        {
            return bundle;
        }

        integrity.Prune();
        var entries = new JsonArray();
        foreach (var (entry, state) in ready)
        {
            if (state.Resource is not { } resource)
            {
                continue;
            }

            var final = entry.LogicalId is null ? resource : WithId(resource, entry.LogicalId, entry.Origin);
            var json = new JsonObject();
            if (state.PublishedFullUrl is { } fullUrl)
            {
                json["fullUrl"] = fullUrl;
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

    // The entry is omitted before projection, but its identity still retires references to it. Only the root
    // members are read: below them the input is past the limit, which is why it was refused.
    private void RefuseUnfit(JsonObject resource, FhirWriteOrigin origin, string? logicalId, string? fullUrl, WriteFailure refusal)
    {
        // The claims are read as the projection would admit them: a CLR char or Uri id names the same target as its text.
        string? type = null, id = null;
        bool readable;
        try
        {
            readable = SuppliedWireCheck.RootReadable(resource)
                && SuppliedWireCheck.TryReadWireString(resource["resourceType"], out type)
                && SuppliedWireCheck.TryReadWireString(resource["id"], out id);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            readable = false;
        }

        if (!readable)
        {
            // Claims that cannot be read with bounded work (an oversized, very deep or untranscodable parsed root),
            // duplicate root members, or a root name, type or id without a faithful wire form: the claims cannot be
            // read. Never prune with an unknown claim set; withhold the Bundle as for too many claims.
            _issues.Add(refusal.ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry.resource"));
            _withheld = true;
            _issues.Add(new WriteFailure(FhirConnectIssueCodes.ResourceWithheld, "the identity claims of a refused entry cannot be read; the Bundle is withheld")
                .ToIssue(FhirConnectIssueSeverity.Error, origin, "Bundle.entry"));
            return;
        }

        if (type is null)
        {
            throw new ArgumentException("The resource has no resourceType.", nameof(resource));
        }

        _issues.Add(refusal.ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry.resource"));
        (_rejected ??= []).Add((type, logicalId ?? id, fullUrl, origin));
    }

    private void ReportInvalidEntry(string problem, string path, FhirWriteOrigin origin) =>
        _issues.Add(WriteFailure.Schema($"{problem}, so this entry is omitted").ToIssue(FhirConnectIssueSeverity.Warning, origin, path));

    private string? ValidLogicalId(string? logicalId, FhirWriteOrigin origin, string resourceType)
    {
        if (logicalId is null || PrimitiveText.IsValidId(logicalId))
        {
            return logicalId;
        }

        // An unknown supplied type (admission rejects it later) is caller text; the path does not repeat it.
        var path = (R4Schema.IsConcreteResource(resourceType) ? resourceType : "Resource") + ".id";
        _issues.Add(WriteFailure.InvalidValue("the logical id is not a valid FHIR id ([A-Za-z0-9-.]{1,64}), so the entry gets no id").ToIssue(FhirConnectIssueSeverity.Warning, origin, path));
        return null;
    }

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
