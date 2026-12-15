// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>The root resource of a converted FHIR source (see <see cref="FhirSourceSummary"/>).</summary>
/// <param name="ResourceType">The root's resource type, for example <c>Bundle</c> or <c>Observation</c>.</param>
/// <param name="LogicalId">The root's <c>id</c>, when it has one.</param>
/// <param name="VersionId">The root's <c>meta.versionId</c>, when it has one.</param>
public sealed record FhirSourceRoot(string ResourceType, string? LogicalId, string? VersionId);
