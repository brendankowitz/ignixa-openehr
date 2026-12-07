// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Builds the collection Bundle a conversion returns. Entries keep the order they were added in. A caller-supplied
/// logical id becomes the resource <c>id</c> and a caller-supplied absolute URI the entry's <c>fullUrl</c>; neither
/// appears otherwise. Inline entries are written through their own <see cref="FhirTargetWriter"/>: a reference
/// mapping whose FHIR path is <c>Bundle.entry.resource</c> (the blood pressure parent model) adds its resource this way.
/// </summary>
/// <remarks>
/// Data problems never throw: an invalid logical id or fullUrl is dropped with an issue, and when the resource already
/// has another id the caller's logical id wins with a warning at the entry's origin. Not thread-safe; one builder per
/// conversion.
/// </remarks>
public sealed partial class FhirBundleBuilder
{
    private readonly ICollection<FhirConnectIssue> _issues;
    private readonly List<Entry> _entries = [];
    private bool _built;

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

    /// <summary>Adds a built resource as the next entry; it is copied, so later changes by the caller do not show.</summary>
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
        if (resource["resourceType"] is not JsonValue typeValue || !typeValue.TryGetValue<string>(out var resourceType))
        {
            throw new ArgumentException("The resource has no resourceType.", nameof(resource));
        }

        _entries.Add(new Entry((JsonObject)resource.DeepClone(), null, origin, ValidLogicalId(logicalId, origin, resourceType), ValidFullUrl(fullUrl, origin)));
    }

    /// <summary>
    /// Adds an entry whose resource is written through the returned writer and built with the Bundle; it is left out
    /// when nothing is written to it. Returns null, with a fatal issue, for an unknown resource type.
    /// </summary>
    /// <param name="resourceType">The resource type.</param>
    /// <param name="origin">The mapping that creates the entry; positions issues about it.</param>
    /// <param name="logicalId">The resource id to set, matching <c>[A-Za-z0-9\-\.]{1,64}</c>; it wins over an id the mapping writes.</param>
    /// <param name="fullUrl">The entry fullUrl, an absolute URI; null for none.</param>
    public FhirTargetWriter? AddInlineEntry(string resourceType, FhirWriteOrigin origin, string? logicalId = null, string? fullUrl = null)
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(origin);
        EnsureOpen();
        var writer = FhirTargetWriter.CreateResource(resourceType, origin, _issues);
        if (writer is not null)
        {
            _entries.Add(new Entry(null, writer, origin, ValidLogicalId(logicalId, origin, resourceType), ValidFullUrl(fullUrl, origin)));
        }

        return writer;
    }

    /// <summary>Builds the Bundle (and every inline entry's resource). The builder cannot be used afterwards.</summary>
    public JsonObject Build()
    {
        EnsureOpen();
        _built = true;
        var entries = new JsonArray();
        foreach (var entry in _entries)
        {
            var resource = entry.Resource ?? entry.Inline!.Build();
            if (entry.Inline is not null && resource.Count == 1)
            {
                continue;
            }

            var json = new JsonObject();
            if (entry.FullUrl is not null)
            {
                json["fullUrl"] = entry.FullUrl;
            }

            json["resource"] = entry.LogicalId is null ? resource : WithId(resource, entry.LogicalId, entry.Origin);
            entries.Add(json);
        }

        var bundle = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection" };
        if (entries.Count > 0)
        {
            bundle["entry"] = entries;
        }

        return bundle;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9\-\.]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FhirIdPattern();

    private string? ValidLogicalId(string? logicalId, FhirWriteOrigin origin, string resourceType)
    {
        if (logicalId is null || FhirIdPattern().IsMatch(logicalId))
        {
            return logicalId;
        }

        _issues.Add(WriteFailure.InvalidValue("the logical id is not a valid FHIR id ([A-Za-z0-9-.]{1,64}), so the entry gets no id").ToIssue(FhirConnectIssueSeverity.Warning, origin, resourceType + ".id"));
        return null;
    }

    private string? ValidFullUrl(string? fullUrl, FhirWriteOrigin origin)
    {
        if (fullUrl is null || Uri.TryCreate(fullUrl, UriKind.Absolute, out _))
        {
            return fullUrl;
        }

        _issues.Add(WriteFailure.InvalidValue("the fullUrl is not an absolute URI, so the entry gets no fullUrl").ToIssue(FhirConnectIssueSeverity.Warning, origin, "Bundle.entry.fullUrl"));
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

    /// <summary>One entry: a copied resource or an inline writer, with its origin and validated identity.</summary>
    private sealed record Entry(JsonObject? Resource, FhirTargetWriter? Inline, FhirWriteOrigin Origin, string? LogicalId, string? FullUrl);
}
