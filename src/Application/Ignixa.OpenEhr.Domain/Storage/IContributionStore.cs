// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>Reads contributions. Contributions are written through <see cref="IOpenEhrUnitOfWork"/>.</summary>
public interface IContributionStore
{
    /// <summary>Gets the contribution, or null if the EHR has none with <paramref name="contributionUid"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<ContributionRecord?> GetAsync(
        TenantId tenantId, Guid ehrId, Guid contributionUid, CancellationToken cancellationToken);
}
