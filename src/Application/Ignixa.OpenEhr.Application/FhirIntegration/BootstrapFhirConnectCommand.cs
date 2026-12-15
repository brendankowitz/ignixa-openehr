// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Provisions the tenant's bootstrapped templates and (re)builds its FHIR Connect engine from
/// <c>{BootstrapPath}/{tenantId}</c> (ruling 8; see <see cref="BootstrapFhirConnectHandler"/>). The host sends it for
/// every configured tenant before it serves requests, and fails startup on a problem; the admin reload endpoint sends it
/// for one tenant, and a problem then keeps the engine in place.
/// </summary>
public sealed record BootstrapFhirConnectCommand(TenantId TenantId) : IRequest<OpenEhrResult<FhirConnectBootstrapView>>;
