// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Reads the subject links of EHRs (EHR_STATUS subject to EHR id). Links change through EHR_STATUS writes: an EHR is
/// linked to the subject its latest stored EHR_STATUS names (<see cref="SubjectKey.TryFromEhrStatus"/> of the stored
/// status), never to a key given separately. Subject keys are compared ordinally in both parts, including trailing whitespace: a
/// namespace or id with a trailing space is a different subject. (A SQL Server store must not rely on <c>=</c>, which
/// ignores trailing spaces even under a binary collation.) Implementations are singletons and must be thread-safe
/// (see <see cref="ITemplateStore"/>).
/// </summary>
public interface ISubjectLinkStore
{
    /// <summary>Gets the id of the tenant's EHR linked to <paramref name="subject"/>, or null if none is.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<Guid?> FindEhrIdAsync(TenantId tenantId, SubjectKey subject, CancellationToken cancellationToken);
}
