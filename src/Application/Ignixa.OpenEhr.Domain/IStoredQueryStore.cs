// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Stores the tenant's stored queries (ITS-REST Definition API): each is one version of one qualified name, and a
/// <c>StoredQueryRecord</c> is never changed once added. An optional port of the store that implements
/// <see cref="ITemplateStore"/>: the application finds it on that store instance
/// (<c>templates as IStoredQueryStore</c>), and a store without it answers 501 for every stored query operation.
/// Implementations are singletons and must be thread-safe (see <see cref="ITemplateStore"/>); data is tenant-scoped, so
/// nothing one tenant does is seen by another.
/// </summary>
/// <remarks>
/// <para>
/// It is not in the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers: a
/// store implements it once it subscribes to the DataLayer test support's opt-in <c>StoredQueryStoreContractTests</c>
/// suite.
/// </para>
/// <para>
/// Names compare ordinally (<c>org.openehr::Compositions</c> and <c>org.openehr::compositions</c> are different
/// queries; a SQL Server store must not rely on a case-insensitive collation, nor on <c>=</c> ignoring trailing spaces)
/// and versions compare numerically (<c>1.0.10</c> is later than <c>1.0.9</c>). <see cref="StoredQueryRecord.Q"/> is
/// stored character for character, as for <see cref="ITemplateStore"/>. The port has no delete: removing a stored
/// query is a later, separate capability.
/// </para>
/// </remarks>
public interface IStoredQueryStore
{
    /// <summary>
    /// Adds <paramref name="query"/> unless the tenant already has a query with its name and version (ordinal name,
    /// numeric version), atomically, so of two concurrent adds of one name and version exactly one wins.
    /// </summary>
    /// <param name="tenantId">The tenant the query belongs to.</param>
    /// <param name="query">The query to add.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>True when it was added; false, with nothing changed, when that name and version exist.</returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is null.</exception>
    Task<bool> AddAsync(TenantId tenantId, StoredQueryRecord query, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the highest version of <paramref name="name"/> that matches <paramref name="version"/> (an exact pattern
    /// selects that version alone), or null when the tenant has none.
    /// </summary>
    /// <param name="tenantId">The tenant whose query it is.</param>
    /// <param name="name">The qualified name, compared ordinally.</param>
    /// <param name="version">The version pattern; <see cref="QueryVersionPattern.Any"/> selects the latest version.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    Task<StoredQueryRecord?> GetAsync(
        TenantId tenantId,
        QualifiedQueryName name,
        QueryVersionPattern version,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists every version of the tenant's queries whose name matches <paramref name="namePattern"/>: all of them for a
    /// null or empty pattern; the names ordinal-equal to it for a pattern that contains <c>::</c>; otherwise the names
    /// whose qualified text starts with it (ordinal). Ordered by qualified name (ordinal), then by version ascending
    /// (numeric).
    /// </summary>
    /// <param name="tenantId">The tenant whose queries are listed.</param>
    /// <param name="namePattern">The name pattern; no other validation is applied to it here.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<IReadOnlyList<StoredQueryRecord>> ListAsync(TenantId tenantId, string? namePattern, CancellationToken cancellationToken);
}
