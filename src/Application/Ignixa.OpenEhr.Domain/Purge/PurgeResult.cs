// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// The outcome of <see cref="IPhysicalDelete.PurgeAsync"/>. Every outcome but <see cref="Purged"/> changed nothing. The
/// store decides them in this order: <see cref="AlreadyPurged"/>, <see cref="EhrNotFound"/>,
/// <see cref="CompositionNotFound"/>, <see cref="PendingReceipt"/>, <see cref="LimitExceeded"/>, then
/// <see cref="Purged"/>.
/// </summary>
public abstract record PurgeResult
{
    // Closed hierarchy: only the nested records derive from this type.
    private PurgeResult()
    {
    }

    /// <summary>The target was removed and <paramref name="Tombstone"/> written; <paramref name="Counts"/> says what was removed.</summary>
    public sealed record Purged(PurgeTombstone Tombstone, PurgeCounts Counts) : PurgeResult
    {
        /// <summary>Gets the tombstone the delete wrote.</summary>
        public PurgeTombstone Tombstone { get; } = Tombstone ?? throw new ArgumentNullException(nameof(Tombstone));

        /// <summary>Gets the rows removed.</summary>
        public PurgeCounts Counts { get; } = Counts ?? throw new ArgumentNullException(nameof(Counts));
    }

    /// <summary>
    /// The target was already removed: <paramref name="Tombstone"/> is the existing tombstone that covers it (the
    /// composition's own, or its EHR's when the EHR's purge removed it). Nothing changed and no tombstone was added.
    /// </summary>
    public sealed record AlreadyPurged(PurgeTombstone Tombstone) : PurgeResult
    {
        /// <summary>Gets the existing tombstone.</summary>
        public PurgeTombstone Tombstone { get; } = Tombstone ?? throw new ArgumentNullException(nameof(Tombstone));
    }

    /// <summary>The EHR does not exist in the tenant (and no tombstone covers the target).</summary>
    public sealed record EhrNotFound : PurgeResult;

    /// <summary>The EHR exists but has no COMPOSITION with the uid (and no tombstone covers it).</summary>
    public sealed record CompositionNotFound : PurgeResult;

    /// <summary>
    /// A receipt in the Pending state exists for a source resource whose association points into the target (ADR 2613,
    /// decision 3): the delete is refused until that receipt settles.
    /// </summary>
    public sealed record PendingReceipt : PurgeResult;

    /// <summary>The delete would remove more rows than the bound it was given; <paramref name="Counts"/> says how many.</summary>
    public sealed record LimitExceeded(PurgeCounts Counts) : PurgeResult
    {
        /// <summary>Gets the rows the delete would have removed.</summary>
        public PurgeCounts Counts { get; } = Counts ?? throw new ArgumentNullException(nameof(Counts));
    }
}
