// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>
/// The ingestion bookkeeping applied in the same transaction as a contribution: the receipt becomes
/// <see cref="ReceiptState.Committed"/> with the contribution uid, the association is upserted, and the checkpoint
/// (for the receipt's source endpoint) is set when provided. The association must point into the contribution's EHR, at
/// a versioned object the contribution writes or the EHR already has; the unit of work checks that at commit time.
/// </summary>
public sealed record IngestionWrite
{
    /// <summary>Initializes a new instance of the <see cref="IngestionWrite"/> class.</summary>
    /// <exception cref="ArgumentException"><paramref name="association"/> is for a different resource than <paramref name="receipt"/>.</exception>
    public IngestionWrite(SourceVersionKey receipt, SourceAssociation? association, DateTimeOffset? checkpoint)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (association is not null && association.Key != receipt.Resource)
        {
            throw new ArgumentException("The association must be for the resource the receipt belongs to.", nameof(association));
        }

        Receipt = receipt;
        Association = association;
        Checkpoint = checkpoint;
    }

    /// <summary>Gets the source version being committed.</summary>
    public SourceVersionKey Receipt { get; }

    /// <summary>Gets the association to upsert, if any.</summary>
    public SourceAssociation? Association { get; }

    /// <summary>Gets the checkpoint to set for <c>Receipt.Resource.SourceEndpoint</c>, if any.</summary>
    public DateTimeOffset? Checkpoint { get; }
}
