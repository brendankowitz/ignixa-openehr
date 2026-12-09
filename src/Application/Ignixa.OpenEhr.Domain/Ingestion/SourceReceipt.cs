// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>
/// The idempotency record of one source version. <paramref name="ContributionUid"/> is set once the receipt is
/// <see cref="ReceiptState.Committed"/>.
/// </summary>
public sealed record SourceReceipt(
    SourceVersionKey Key,
    ReceiptState State,
    int Attempts,
    string? LastError,
    Guid? ContributionUid);
