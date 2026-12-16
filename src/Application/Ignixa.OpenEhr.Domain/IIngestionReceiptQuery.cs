// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Lists ingestion receipts by state, for an operator to find the source versions that failed (poison). An optional
/// port of the store that implements <see cref="IIngestionStore"/>: the application finds it on that store instance
/// (<c>ingestion as IIngestionReceiptQuery</c>) and answers 501 for a store without it. Implementations are singletons
/// and must be thread-safe (see <see cref="ITemplateStore"/>); data is tenant-scoped.
/// </summary>
/// <remarks>
/// It is not in the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers:
/// a store implements it once it subscribes to the DataLayer test support's opt-in
/// <c>IngestionReceiptQueryContractTests</c> suite (the in-memory store and the SQL Server store do; the latter needs
/// schema v4, migration 0004, applied before the receipt listing is used).
/// </remarks>
public interface IIngestionReceiptQuery
{
    /// <summary>The largest <c>limit</c> of <see cref="ListReceiptsAsync"/>.</summary>
    const int MaxLimit = 1000;

    /// <summary>
    /// Lists the receipts of <paramref name="tenantId"/> in <paramref name="state"/>, of <paramref name="sourceEndpoint"/>
    /// when it is given (ordinal), ordered by key: by <see cref="SourceResourceKey.SourceEndpoint"/>,
    /// <see cref="SourceResourceKey.ResourceType"/>, <see cref="SourceResourceKey.LogicalId"/> and then
    /// <see cref="SourceVersionKey.VersionId"/>, each compared ordinally (UTF-16 code units, as
    /// <see cref="string.CompareOrdinal(string, string)"/>; a SQL store needs a binary collation). Keyset-paged: at most
    /// <paramref name="limit"/> receipts whose key is after <paramref name="after"/> in that order (exclusive; it need not
    /// be a stored key), or from the first when it is null. The next page is the one after the last key returned; a page
    /// shorter than <paramref name="limit"/> is the last.
    /// </summary>
    /// <param name="tenantId">The tenant whose receipts are listed.</param>
    /// <param name="state">The state of the receipts to list.</param>
    /// <param name="sourceEndpoint">The source endpoint whose receipts are listed, or null for every endpoint.</param>
    /// <param name="limit">The most receipts to return: 1 to <see cref="MaxLimit"/>.</param>
    /// <param name="after">The key the page starts after, or null for the first page.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is not 1 to <see cref="MaxLimit"/>.</exception>
    Task<IReadOnlyList<SourceReceipt>> ListReceiptsAsync(
        TenantId tenantId,
        ReceiptState state,
        string? sourceEndpoint,
        int limit,
        SourceVersionKey? after,
        CancellationToken cancellationToken);
}
