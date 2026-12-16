// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// Lists the FHIR source versions of a tenant that failed for good (poison: the FHIR sync job gave up on them after
/// <see cref="FhirSyncTenant.MaxAttempts"/> attempts), for an operator; see <see cref="ListFailedFhirReceiptsHandler"/>.
/// </summary>
/// <param name="TenantId">The tenant whose failed receipts are listed.</param>
/// <param name="Limit">The most receipts in the page: 1 to 1000.</param>
/// <param name="After">The key the page starts after (the previous page's <see cref="FailedFhirReceiptsView.Next"/>), or null for the first page.</param>
public sealed record ListFailedFhirReceiptsQuery(TenantId TenantId, int Limit, SourceVersionKey? After)
    : IRequest<OpenEhrResult<FailedFhirReceiptsView>>;
