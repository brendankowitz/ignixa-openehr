// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>Identifies a source resource (a FHIR resource) independent of its version. All parts are non-empty.</summary>
public sealed record SourceResourceKey
{
    /// <summary>Initializes a new instance of the <see cref="SourceResourceKey"/> class.</summary>
    /// <exception cref="ArgumentException">A part is empty.</exception>
    /// <exception cref="ArgumentNullException">A part is null.</exception>
    public SourceResourceKey(string sourceEndpoint, string resourceType, string logicalId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceEndpoint);
        ArgumentException.ThrowIfNullOrEmpty(resourceType);
        ArgumentException.ThrowIfNullOrEmpty(logicalId);
        SourceEndpoint = sourceEndpoint;
        ResourceType = resourceType;
        LogicalId = logicalId;
    }

    /// <summary>Gets the endpoint the resource was read from.</summary>
    public string SourceEndpoint { get; }

    /// <summary>Gets the resource type name.</summary>
    public string ResourceType { get; }

    /// <summary>Gets the resource logical id.</summary>
    public string LogicalId { get; }
}
