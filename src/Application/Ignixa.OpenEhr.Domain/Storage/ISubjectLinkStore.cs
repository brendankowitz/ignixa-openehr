// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Reads the subject links of EHRs (EHR_STATUS subject to EHR id). Links change through EHR_STATUS writes: an EHR is
/// linked to the subject its latest EHR_STATUS names (<see cref="VersionWrite.Subject"/>, derived from the stored status),
/// never to a key given separately.
/// </summary>
public interface ISubjectLinkStore
{
    /// <summary>Gets the id of the tenant's EHR linked to <paramref name="subject"/>, or null if none is.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<Guid?> FindEhrIdAsync(TenantId tenantId, SubjectKey subject, CancellationToken cancellationToken);
}
