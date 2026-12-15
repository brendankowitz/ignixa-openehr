// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>The Patient a converted FHIR source is about (see <see cref="FhirSourceSummary"/>); the resource type is always Patient.</summary>
/// <param name="LogicalId">The Patient's logical id.</param>
/// <param name="AbsoluteBase">The FHIR base of an absolute subject reference, when the reference was absolute.</param>
public sealed record FhirSourceSubject(string LogicalId, string? AbsoluteBase);
