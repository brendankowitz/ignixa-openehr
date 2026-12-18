// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// The rows a physical delete removes (or, refused over its bound, would remove), by class. <see cref="Rows"/>, their sum,
/// is what the bound of <see cref="IPhysicalDelete.PurgeAsync"/> is compared with. Every count is non-negative.
/// </summary>
/// <param name="Versions">The versions of every removed versioned object, logical deletions included.</param>
/// <param name="VersionedObjects">The removed versioned objects (compositions, and for an EHR its EHR_STATUS and FOLDER).</param>
/// <param name="ContributionsRemoved">The contributions removed whole (all their versions were removed).</param>
/// <param name="ContributionsTrimmed">The contributions kept with the removed versions' references taken out.</param>
/// <param name="ItemTags">The ITEM_TAGs removed, on the removed versioned objects and on their versions.</param>
/// <param name="Receipts">The ingestion receipts removed.</param>
/// <param name="Associations">The source associations removed.</param>
public sealed record PurgeCounts(
    int Versions,
    int VersionedObjects,
    int ContributionsRemoved,
    int ContributionsTrimmed,
    int ItemTags,
    int Receipts,
    int Associations)
{
    /// <summary>Gets the versions removed.</summary>
    public int Versions { get; } = NonNegative(Versions);

    /// <summary>Gets the versioned objects removed.</summary>
    public int VersionedObjects { get; } = NonNegative(VersionedObjects);

    /// <summary>Gets the contributions removed whole.</summary>
    public int ContributionsRemoved { get; } = NonNegative(ContributionsRemoved);

    /// <summary>Gets the contributions trimmed.</summary>
    public int ContributionsTrimmed { get; } = NonNegative(ContributionsTrimmed);

    /// <summary>Gets the item tags removed.</summary>
    public int ItemTags { get; } = NonNegative(ItemTags);

    /// <summary>Gets the receipts removed.</summary>
    public int Receipts { get; } = NonNegative(Receipts);

    /// <summary>Gets the associations removed.</summary>
    public int Associations { get; } = NonNegative(Associations);

    /// <summary>Gets the sum of every count.</summary>
    public long Rows =>
        (long)Versions + VersionedObjects + ContributionsRemoved + ContributionsTrimmed + ItemTags + Receipts + Associations;

    private static int NonNegative(int value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? name = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, name);
        return value;
    }
}
