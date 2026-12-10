// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Stores operational templates per tenant. Template ids are compared ordinally, including trailing whitespace:
/// <c>"vitals"</c> and <c>"vitals "</c> are different templates. (A SQL Server store must not rely on <c>=</c>, which
/// ignores trailing spaces even under a binary collation.) <see cref="TemplateRecord.OptXml"/> is stored character
/// for character (BOM, XML declaration, CRLF, non-ASCII and surrogate pairs included); a SQL store must use
/// <c>nvarchar(max)</c>, not <c>xml</c>.
/// </summary>
/// <remarks>
/// Implementations are registered as singletons and called concurrently: they must be thread-safe, and must not rely
/// on a per-request scope or connection. The singleton <c>TemplateCatalog</c> depends on this store and caches what it
/// reads, so it must share this store's lifetime and state.
/// </remarks>
public interface ITemplateStore
{
    /// <summary>Adds <paramref name="templateRecord"/>; returns false, changing nothing, if its template id already exists.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<bool> AddAsync(TenantId tenantId, TemplateRecord templateRecord, CancellationToken cancellationToken);

    /// <summary>Gets the template by ordinal template id, or null if there is none.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<TemplateRecord?> GetAsync(TenantId tenantId, string templateId, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the tenant's templates ordered by template id (ordinal), OPT bodies included. A store may also implement
    /// <see cref="ITemplateSummaryStore"/> to list the same templates without reading their bodies; listing callers use
    /// it when present. (F81 may narrow this method once every store implements that port.)
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<IReadOnlyList<TemplateRecord>> ListAsync(TenantId tenantId, CancellationToken cancellationToken);
}
