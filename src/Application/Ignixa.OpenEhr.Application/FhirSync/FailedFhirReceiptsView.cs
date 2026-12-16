// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Ingestion;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>One page of <see cref="ListFailedFhirReceiptsQuery"/>.</summary>
/// <param name="Receipts">The failed receipts, in key order (see <c>IIngestionReceiptQuery</c>).</param>
/// <param name="Next">
/// The key to pass as the next query's <c>After</c> when the page is full (there may be more), else null (the last page).
/// </param>
public sealed record FailedFhirReceiptsView(IReadOnlyList<FailedFhirReceiptView> Receipts, SourceVersionKey? Next);
