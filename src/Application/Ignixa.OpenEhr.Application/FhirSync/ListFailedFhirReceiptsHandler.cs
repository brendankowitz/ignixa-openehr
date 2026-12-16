// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Handles <see cref="ListFailedFhirReceiptsQuery"/> (ruling 2): the <see cref="ReceiptState.Failed"/> receipts of the
/// tenant's FHIR source (its <see cref="FhirIntegrationTenant.SourceBaseUrl"/> as the receipts' endpoint), one
/// keyset page in key order, through the optional <see cref="IIngestionReceiptQuery"/> port of the ingestion store.
/// </summary>
/// <remarks>
/// Problems, each a fixed message, checked in this order: a store that does not implement <see cref="IIngestionReceiptQuery"/>
/// (the in-memory store and, from schema v4 (migration 0004, applied before the listing is used), the SQL Server store
/// implement it) is <see cref="OpenEhrProblem.NotSupported"/> (501); a tenant the FHIR integration
/// does not serve is <see cref="OpenEhrProblem.NotSupported"/> (501, <c>$commit</c>'s text); a limit outside 1 to
/// <see cref="IIngestionReceiptQuery.MaxLimit"/> is <see cref="OpenEhrProblem.Invalid"/> (400). The receipts' last
/// errors are the sync job's own fixed sentences (it is the only writer of failures), returned as stored.
/// </remarks>
public sealed class ListFailedFhirReceiptsHandler(FhirIntegrationSettings settings, IIngestionStore ingestion)
    : IRequestHandler<ListFailedFhirReceiptsQuery, OpenEhrResult<FailedFhirReceiptsView>>
{
    private const string UnsupportedStorage = "This server's storage cannot list FHIR ingestion receipts.";
    private const string BadLimit = "The limit must be from 1 to 1000.";

    private readonly FhirIntegrationSettings _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly IIngestionReceiptQuery? _receipts = (ingestion ?? throw new ArgumentNullException(nameof(ingestion))) as IIngestionReceiptQuery;

    /// <inheritdoc />
    public async Task<OpenEhrResult<FailedFhirReceiptsView>> HandleAsync(ListFailedFhirReceiptsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_receipts is null)
        {
            return new OpenEhrProblem.NotSupported(UnsupportedStorage);
        }

        if (!_settings.TryGetTenant(request.TenantId, out FhirIntegrationTenant? tenant))
        {
            return new OpenEhrProblem.NotSupported(FhirSourceConverter.NotConfigured);
        }

        if (request.Limit is < 1 or > IIngestionReceiptQuery.MaxLimit)
        {
            return new OpenEhrProblem.Invalid([BadLimit]);
        }

        IReadOnlyList<SourceReceipt> page = await _receipts
            .ListReceiptsAsync(request.TenantId, ReceiptState.Failed, tenant.SourceBaseUrl, request.Limit, request.After, cancellationToken)
            .ConfigureAwait(false);
        return new FailedFhirReceiptsView(
            [.. page.Select(receipt => new FailedFhirReceiptView(receipt.Key, receipt.Attempts, receipt.LastError))],
            page.Count == request.Limit ? page[^1].Key : null);
    }
}
