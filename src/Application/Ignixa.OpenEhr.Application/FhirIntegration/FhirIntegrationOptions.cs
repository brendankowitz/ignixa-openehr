// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Configuration of the built-in FHIR integration (ADR 2612), bound by the host from <c>OpenEhr:FhirIntegration</c>.
/// A mutable bag for binding only: <see cref="FhirIntegrationSettings"/> validates it
/// (<see cref="FhirIntegrationOptionsValidator"/>) and snapshots it when it is constructed, which
/// <see cref="OpenEhrApplicationModule"/> does when the container is built, so malformed configuration fails startup and
/// later changes to this object have no effect. The defaults (no bootstrap path, no tenant) enable the integration for
/// no tenant.
/// </summary>
public sealed class FhirIntegrationOptions
{
    /// <summary>
    /// Gets or sets the directory the tenants' templates and mappings are provisioned from at startup
    /// (<c>{BootstrapPath}/{tenantId}/templates/*.opt</c> and <c>{BootstrapPath}/{tenantId}/mappings/**</c>), or null
    /// for none. When set it must not be blank.
    /// </summary>
    /// <remarks>
    /// The directory and everything under it is operator-owned configuration: it must be writable only by the operator.
    /// Bootstrap refuses the directory when it is itself a link (symbolic link or junction), and refuses links inside it,
    /// but does not check the folders above it, which the operator secures.
    /// </remarks>
    public string? BootstrapPath { get; set; }

    /// <summary>Gets the tenants the integration serves, each at most once.</summary>
    public IList<FhirIntegrationTenantOptions> Tenants { get; } = new List<FhirIntegrationTenantOptions>();
}
