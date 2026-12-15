// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>Identity of the supplied R4 root, not the virtual Bundle used to read a bare resource.</summary>
/// <param name="ResourceType">The admitted R4 resource type.</param>
/// <param name="LogicalId">The admitted logical id, or null when unavailable.</param>
/// <param name="VersionId">The admitted <c>meta.versionId</c>, or null when unavailable.</param>
public sealed record FhirSourceRoot(string ResourceType, string? LogicalId, string? VersionId);
