// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Reads contributions. Contributions are written through <see cref="IOpenEhrUnitOfWork"/>. Implementations are
/// singletons and must be thread-safe (see <see cref="ITemplateStore"/>).
/// </summary>
public interface IContributionStore
{
    /// <summary>Gets the contribution, or null if the EHR has none with <paramref name="contributionUid"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<ContributionRecord?> GetAsync(
        TenantId tenantId, Guid ehrId, Guid contributionUid, CancellationToken cancellationToken);

    /// <summary>
    /// Whether any EHR of the tenant has a contribution with <paramref name="contributionUid"/>. Contribution uids are
    /// unique within a tenant (a commit reusing one is <see cref="CommitResult.ContributionAlreadyExists"/>), so this
    /// answers whether that uid is still free there; another tenant's contributions are never seen.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<bool> ExistsAsync(TenantId tenantId, Guid contributionUid, CancellationToken cancellationToken);
}
