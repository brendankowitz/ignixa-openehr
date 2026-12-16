// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Configuration of the FHIR sync job (ADR 2612 §10), bound by the host from <c>OpenEhr:FhirSync</c>. A mutable bag for
/// binding only: <see cref="FhirSyncSettings"/> validates it (<see cref="FhirSyncOptionsValidator"/>) against the FHIR
/// integration's tenants and snapshots it when it is constructed, which <see cref="OpenEhrApplicationModule"/> does when
/// the container is built, so malformed configuration fails startup and later changes to this object have no effect.
/// The default (no tenant) syncs no tenant.
/// </summary>
public sealed class FhirSyncOptions
{
    /// <summary>Gets the tenants the sync job polls, each at most once.</summary>
    public IList<FhirSyncTenantOptions> Tenants { get; } = new List<FhirSyncTenantOptions>();
}
