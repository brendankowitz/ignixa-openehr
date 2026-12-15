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
    private Dictionary<string, (int Count, SourceResource? Only)>? _containedById;
    private SourceElement? _element;
    private string? _serviceBase;
    private bool _incompleteOrigin;
    private (bool Unusable, string? Scope) _subjectOrigin;

    internal SourceResource(int ordinal, string resourceType, JsonObject json, string viewPath, IReadOnlyList<SourceEntry> entryRecords)
    {
        Ordinal = ordinal;
        ResourceType = resourceType;
        Json = json;
        ViewPath = viewPath;
        EntryRecords = entryRecords;
        Entries = [.. entryRecords.Select(entry => entry.Resource).OfType<SourceResource>()];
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

    /// <summary>Gets the resource this one is part of: the Bundle of an entry, the container of a contained resource, the owner of an embedded one.</summary>
    public SourceResource? Parent { get; private set; }

    /// <summary>Gets whether the resource is a Bundle entry.</summary>
    public bool IsEntry { get; private set; }

    /// <summary>Gets the resources this one contains, in wire order.</summary>
    public IReadOnlyList<SourceResource> Contained => _contained;

    /// <summary>
    /// Returns how many contained resources have <paramref name="id"/> and, when there is one, which. The ids are indexed
    /// on first use (admission has joined every contained resource by then), so a lookup is one hash of the id.
    /// </summary>
    internal (int Count, SourceResource? Only) CountContained(ReadOnlySpan<char> id)
    {
        if (_containedById is null)
        {
            _containedById = new(StringComparer.Ordinal);
            foreach (var contained in _contained)
            {
                if (contained.Id is { } containedId)
                {
                    _containedById[containedId] = _containedById.TryGetValue(containedId, out var known) ? (known.Count + 1, known.Only) : (1, contained);
                }
            }
        }

        return _containedById.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(id, out var found) ? found : (0, null);
    }

    /// <summary>Gets, for a Bundle, its entry resources that were read, in wire order.</summary>
    public IReadOnlyList<SourceResource> Entries { get; }

    /// <summary>Gets the resource as a typed element of the source view.</summary>
    public SourceElement Element => _element ?? throw new InvalidOperationException("The resource is not part of a source view.");

    /// <summary>Gets, for a Bundle, what each of its entries claims to be.</summary>
    internal IReadOnlyList<SourceEntry> EntryRecords { get; }

    /// <summary>Gets, for a Bundle, the index of its entries; set once the source view is built.</summary>
    internal BundleSourceIndex? Index { get; set; }

    /// <summary>Gets the namespace the resource's references resolve in: its Bundle's entries, or those of the resource it is part of.</summary>
    internal BundleSourceIndex? Namespace => NamespaceOwner?.Index;

    /// <summary>Whether the enclosing entry supplied a fullUrl that admission could not read in full.</summary>
    internal bool IncompleteOrigin
    {
        get => IsEntry ? _incompleteOrigin : Parent?.IncompleteOrigin == true;
        set => _incompleteOrigin = value;
    }

    /// <summary>Gets the Bundle whose entries are the resource's namespace: the Bundle of an entry, or that of the resource it is part of.</summary>
    internal SourceResource? NamespaceOwner => IsEntry ? Parent : Parent?.NamespaceOwner;

    /// <summary>Gets the REST base relative references resolve against: that of its entry's RESTful fullUrl, or of the resource it is part of.</summary>
    internal string? ServiceBase
    {
        get => IsEntry ? _serviceBase : Parent?.ServiceBase;
        set => _serviceBase = value;
    }

    /// <summary>Gets the entry's D4 base verdict and opaque-name scope, inherited by contained and embedded resources.
    /// An absent fullUrl or accepted canonical URN needs neither a REST base nor a separate opaque scope.</summary>
    internal (bool Unusable, string? Scope) SubjectOrigin
    {
        get => IsEntry ? _subjectOrigin : Parent?.SubjectOrigin ?? default;
        set => _subjectOrigin = value;
    }

    /// <summary>Gets the valid fullUrl, as supplied, of an entry that is a reference target.</summary>
    internal string? FullUrl { get; set; }

    /// <summary>
    /// Gets where the resource is in the source view (<c>Bundle.entry[2].resource</c>, <c>….contained[0]</c>), which
    /// is also its <c>IElement.Location</c>. Built from R4 element names and indices only.
    /// </summary>
    internal string ViewPath { get; }

    internal JsonObject Json { get; }

    internal void Attach(SourceElement element) => _element = element;

    /// <summary>Makes this resource part of <paramref name="parent"/>: contained in it, one of its entries, or embedded in it.</summary>
    internal void JoinParent(SourceResource parent, SourceResourceRole role)
    {
        Parent = parent;
        IsEntry = role == SourceResourceRole.Entry;
        if (role == SourceResourceRole.Contained)
        {
            Container = parent;
            parent._contained.Add(this);
        }
    }
}
