// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>Identifies one version of a source resource; the key of an ingestion receipt.</summary>
public sealed record SourceVersionKey
{
    /// <summary>Initializes a new instance of the <see cref="SourceVersionKey"/> class.</summary>
    /// <exception cref="ArgumentException"><paramref name="versionId"/> is empty.</exception>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public SourceVersionKey(SourceResourceKey resource, string versionId)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentException.ThrowIfNullOrEmpty(versionId);
        Resource = resource;
        VersionId = versionId;
    }

    /// <summary>Gets the resource the version belongs to.</summary>
    public SourceResourceKey Resource { get; }

    /// <summary>Gets the resource version id.</summary>
    public string VersionId { get; }
}
