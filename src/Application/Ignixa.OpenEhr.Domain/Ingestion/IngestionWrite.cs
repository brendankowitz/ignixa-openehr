// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Ingestion;

/// <summary>
/// The ingestion bookkeeping applied in the same transaction as a contribution: the receipt becomes
/// <see cref="ReceiptState.Committed"/> with the contribution uid, the association is upserted, and the checkpoint
/// (for the receipt's source endpoint) is set when provided. The association must point into the contribution's EHR, at
/// a versioned object the contribution writes or the EHR already has; the unit of work checks that at commit time. A
/// stated <see cref="ExpectedAssociation"/> is a further precondition of the commit.
/// </summary>
public sealed record IngestionWrite
{
    private readonly AssociationPrecondition? _expectedAssociation;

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

    /// <summary>
    /// Gets the association of <c>Receipt.Resource</c> the writer read before planning, which the commit must still find
    /// (see <see cref="AssociationPrecondition"/>), or null when the writer states no precondition, in which case the
    /// association is not checked (the behaviour of writes that predate the precondition).
    /// </summary>
    /// <remarks>
    /// Every store must enforce a stated precondition atomically with the commit, with the same isolation as the receipt
    /// check: on a mismatch it returns <see cref="Storage.CommitResult.AssociationConflict"/> and applies nothing. The
    /// opt-in <c>IngestionAssociationClaimContractTests</c> suite of the DataLayer test support is that obligation's
    /// test, and a store enforces the precondition once it subscribes to that suite. A store either declares that it
    /// enforces it (its unit of work is <see cref="IEnforcesCommitPreconditions"/>) or is never given it: a store
    /// that has not subscribed yet (the SQL Server store until it does) would ignore it, so the application states it
    /// only to a unit of work that declares the capability and refuses the operations that rely on it otherwise.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Set to a precondition whose expected association is for a different resource than <see cref="Receipt"/>.
    /// </exception>
    public AssociationPrecondition? ExpectedAssociation
    {
        get => _expectedAssociation;
        init
        {
            if (value?.Expected is { } expected && expected.Key != Receipt.Resource)
            {
                throw new ArgumentException(
                    "The expected association must be for the resource the receipt belongs to.", nameof(value));
            }

            _expectedAssociation = value;
        }
    }
}
