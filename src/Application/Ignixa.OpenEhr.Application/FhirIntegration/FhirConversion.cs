// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>A FHIR source the tenant's engine converted (see <see cref="FhirSourceConverter"/>).</summary>
/// <param name="Tenant">The tenant's FHIR integration configuration.</param>
/// <param name="Result">The engine's result, issues and fidelity included; its value may be null or metadata only.</param>
/// <param name="Summary">What the engine established about the source; null when that is unavailable.</param>
internal sealed record FhirConversion(FhirIntegrationTenant Tenant, FhirConnectResult<Composition> Result, FhirSourceSummary? Summary);
