// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Reads from a tenant's FHIR source: the outbound trust boundary of the sync job. The one operation is a GET of a URI
/// under the tenant's source base URL (a history page, or a resource read); the caller builds the URI and parses the
/// body. Implementations are singletons and thread-safe.
/// </summary>
public interface IFhirSourceClient
{
    /// <summary>
    /// GETs <paramref name="requestUri"/> from the FHIR source of <paramref name="tenantId"/>. A URI that is not under the
    /// tenant's source base URL (<see cref="FhirSyncTenant.IsUnderSourceBase"/>) is refused without being sent. A success
    /// body over the tenant's <c>MaxResponseBytes</c> is a <see cref="FhirSourceRead.TooLarge"/>; every other failure the
    /// source or the network can cause (a status other than success, 404 or 410, a redirect, a timeout, an unreachable
    /// host, refused credentials) is a <see cref="FhirSourceRead.Failed"/> with a
    /// fixed reason, never an exception.
    /// </summary>
    /// <param name="tenantId">A tenant of <see cref="FhirSyncSettings"/>.</param>
    /// <param name="requestUri">The absolute URI to read.</param>
    /// <param name="cancellationToken">The token to cancel the read.</param>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> has no sync configuration.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    Task<FhirSourceRead> GetAsync(TenantId tenantId, Uri requestUri, CancellationToken cancellationToken);
}
