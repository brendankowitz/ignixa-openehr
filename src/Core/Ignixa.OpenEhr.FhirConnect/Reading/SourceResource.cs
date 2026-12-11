// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// One resource the reader admitted: the root Bundle (real or virtual), a Bundle entry, a contained resource or a
/// resource embedded in another (<c>Parameters.parameter.resource</c>). It has an internal ordinal identity, never a
/// persisted one, and its JSON is the reader's private snapshot.
/// </summary>
internal sealed class SourceResource
{
    private readonly List<SourceResource> _contained = [];
    private SourceElement? _element;

    internal SourceResource(int ordinal, string resourceType, JsonObject json, string viewPath, IReadOnlyList<SourceResource> entries)
    {
        Ordinal = ordinal;
        ResourceType = resourceType;
        Json = json;
        ViewPath = viewPath;
        Entries = entries;
        Id = json["id"] is JsonValue id ? id.GetValue<string>() : null;
        VersionId = json["meta"]?["versionId"] is JsonValue version ? version.GetValue<string>() : null;
    }

    /// <summary>Gets the admission order of the resource: unique within one source, stable across repeated reads of the same input.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the concrete R4 resource type.</summary>
    public string ResourceType { get; }

    /// <summary>Gets the logical id (a valid R4 id), or null.</summary>
    public string? Id { get; }

    /// <summary>Gets <c>meta.versionId</c> (a valid R4 id), or null.</summary>
    public string? VersionId { get; }

    /// <summary>Gets the resource that contains this one, for a contained resource.</summary>
    public SourceResource? Container { get; private set; }

    /// <summary>Gets the resources this one contains, in wire order.</summary>
    public IReadOnlyList<SourceResource> Contained => _contained;

    /// <summary>Gets, for a Bundle, its entry resources that were read, in wire order.</summary>
    public IReadOnlyList<SourceResource> Entries { get; }

    /// <summary>Gets the resource as a typed element of the source view.</summary>
    public SourceElement Element => _element ?? throw new InvalidOperationException("The resource is not part of a source view.");

    /// <summary>
    /// Gets where the resource is in the source view (<c>Bundle.entry[2].resource</c>, <c>….contained[0]</c>), which
    /// is also its <c>IElement.Location</c>. Built from R4 element names and indices only.
    /// </summary>
    internal string ViewPath { get; }

    internal JsonObject Json { get; }

    internal void Attach(SourceElement element) => _element = element;

    internal void AdoptBy(SourceResource container)
    {
        Container = container;
        container._contained.Add(this);
    }
}
