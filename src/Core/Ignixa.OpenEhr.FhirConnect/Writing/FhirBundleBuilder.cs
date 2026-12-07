// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Builds the collection Bundle a conversion returns. Entries keep the order they were added in and carry their
/// <c>resource</c>, plus a <c>fullUrl</c> (<c>urn:uuid:</c>) only when the caller supplies an id, which also becomes the
/// resource id. Inline entries are written through their own <see cref="FhirTargetWriter"/>: a reference mapping whose
/// FHIR path is <c>Bundle.entry.resource</c> (the blood pressure parent model) adds its resource this way.
/// </summary>
/// <remarks>Not thread-safe; one builder per conversion.</remarks>
public sealed class FhirBundleBuilder
{
    private readonly ICollection<FhirConnectIssue> _issues;
    private readonly List<(JsonObject? Resource, FhirTargetWriter? Inline, Guid? Id)> _entries = [];
    private bool _built;

    /// <param name="issues">Receives the issues of the inline entries' writers. The caller owns it.</param>
    public FhirBundleBuilder(ICollection<FhirConnectIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        _issues = issues;
    }

    /// <summary>Adds a built resource as the next entry; it is copied, so later changes by the caller do not show.</summary>
    /// <exception cref="ArgumentException">The resource has no <c>resourceType</c>, or an id other than <paramref name="id"/>.</exception>
    public void AddEntry(JsonObject resource, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(resource);
        EnsureOpen();
        if (resource["resourceType"] is not JsonValue type || !type.TryGetValue<string>(out _))
        {
            throw new ArgumentException("The resource has no resourceType.", nameof(resource));
        }

        if (id is { } supplied && !HasIdOrNone(resource, supplied))
        {
            throw new ArgumentException("The resource already has a different id.", nameof(resource));
        }

        _entries.Add(((JsonObject)resource.DeepClone(), null, id));
    }

    /// <summary>
    /// Adds an entry whose resource is written through the returned writer and built with the Bundle; it is left out
    /// when nothing is written to it. Returns null, with a fatal issue, for an unknown resource type.
    /// </summary>
    public FhirTargetWriter? AddInlineEntry(string resourceType, FhirWriteOrigin origin, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(origin);
        EnsureOpen();
        var writer = FhirTargetWriter.CreateResource(resourceType, origin, _issues);
        if (writer is not null)
        {
            _entries.Add((null, writer, id));
        }

        return writer;
    }

    /// <summary>Builds the Bundle (and every inline entry's resource). The builder cannot be used afterwards.</summary>
    /// <exception cref="InvalidOperationException">An inline resource was given an id other than its entry's.</exception>
    public JsonObject Build()
    {
        EnsureOpen();
        _built = true;
        var entries = new JsonArray();
        foreach (var (resource, inline, id) in _entries)
        {
            var built = resource ?? inline!.Build();
            if (inline is not null && built.Count == 1)
            {
                continue;
            }

            entries.Add(Entry(built, id));
        }

        var bundle = new JsonObject { ["resourceType"] = "Bundle", ["type"] = "collection" };
        if (entries.Count > 0)
        {
            bundle["entry"] = entries;
        }

        return bundle;
    }

    private static JsonObject Entry(JsonObject resource, Guid? id)
    {
        if (id is not { } supplied)
        {
            return new JsonObject { ["resource"] = resource };
        }

        if (!HasIdOrNone(resource, supplied))
        {
            throw new InvalidOperationException("An inline entry's resource was written with an id other than the entry's.");
        }

        var text = supplied.ToString("D");
        return new JsonObject { ["fullUrl"] = "urn:uuid:" + text, ["resource"] = WithId(resource, text) };
    }

    private static bool HasIdOrNone(JsonObject resource, Guid id) =>
        resource["id"] is not { } existing || (existing is JsonValue value && value.TryGetValue<string>(out var text) && text == id.ToString("D"));

    /// <summary>Returns the resource with <c>id</c> right after <c>resourceType</c>.</summary>
    private static JsonObject WithId(JsonObject resource, string id)
    {
        var result = new JsonObject();
        foreach (var (key, value) in resource)
        {
            if (key == "id")
            {
                continue;
            }

            result[key] = value?.DeepClone();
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
