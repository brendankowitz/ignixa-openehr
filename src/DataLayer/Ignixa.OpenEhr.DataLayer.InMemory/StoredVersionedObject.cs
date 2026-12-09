// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>A versioned object and its versions in ascending order; at least one version is always present.</summary>
internal sealed class StoredVersionedObject(Guid uid, Guid ehrId, VersionedObjectKind kind, StoredVersion first)
{
    private readonly List<StoredVersion> _versions = [first];

    public Guid Uid { get; } = uid;

    public Guid EhrId { get; } = ehrId;

    public VersionedObjectKind Kind { get; } = kind;

    /// <summary>Gets the time the object was created: the commit time of its first version.</summary>
    public DateTimeOffset TimeCreated { get; } = first.TimeCommitted;

    public IReadOnlyList<StoredVersion> Versions => _versions;

    public StoredVersion Latest => _versions[^1];

    public void Add(StoredVersion version) => _versions.Add(version);

    public VersionedObjectRecord ToRecord() => new(Uid, EhrId, Kind, TimeCreated);
}
