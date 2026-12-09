// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Reads EHRs. Writes happen through <see cref="IOpenEhrUnitOfWork"/>. Implementations are singletons and must be
/// thread-safe (see <see cref="ITemplateStore"/>).
/// </summary>
public interface IEhrStore
{
    /// <summary>Gets the EHR, or null if the tenant has no such EHR.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<EhrRecord?> GetAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken);
}
