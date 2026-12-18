// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// The rows a physical delete removes (or, refused over its bound, would remove), by class: every row of its closure, as
/// one logical row per record whatever a store's physical layout. <see cref="Rows"/>, their sum, is what the bound of
/// <see cref="IPhysicalDelete.PurgeAsync"/> is compared with, so every store counts the same data the same way. Rows a
/// store derives from the versions it stores (a node index, a path-index side table, an in-memory template reference
/// count) are not counted: they follow from <see cref="Versions"/>, and a store bounds their cost through it. Every count
/// is non-negative.
/// </summary>
/// <param name="Versions">The versions of every removed versioned object, logical deletions included.</param>
/// <param name="VersionedObjects">The removed versioned objects (compositions, and for an EHR its EHR_STATUS and FOLDER).</param>
/// <param name="ContributionsRemoved">The contributions removed whole (all their versions were removed).</param>
/// <param name="ContributionsTrimmed">The contributions kept with the removed versions' references taken out.</param>
/// <param name="ItemTags">The ITEM_TAGs removed, on the removed versioned objects and on their versions.</param>
/// <param name="Receipts">The ingestion receipts removed.</param>
/// <param name="Associations">The source associations removed.</param>
/// <param name="Ehrs">The EHR records removed: 1 for an EHR purge, 0 for a composition purge.</param>
/// <param name="DirectoryLinks">The EHR's directory link, when an EHR purge removes one: 0 or 1.</param>
/// <param name="SubjectLinks">The EHR's subject link (one link, whichever ways a store indexes it), when an EHR purge removes one: 0 or 1.</param>
public sealed record PurgeCounts(
    int Versions,
    int VersionedObjects,
    int ContributionsRemoved,
    int ContributionsTrimmed,
    int ItemTags,
    int Receipts,
    int Associations,
    int Ehrs,
    int DirectoryLinks,
    int SubjectLinks)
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

    /// <summary>Gets the EHR records removed.</summary>
    public int Ehrs { get; } = NonNegative(Ehrs);

    /// <summary>Gets the directory links removed.</summary>
    public int DirectoryLinks { get; } = NonNegative(DirectoryLinks);

    /// <summary>Gets the subject links removed.</summary>
    public int SubjectLinks { get; } = NonNegative(SubjectLinks);

    /// <summary>Gets the sum of every count.</summary>
    public long Rows =>
        (long)Versions + VersionedObjects + ContributionsRemoved + ContributionsTrimmed + ItemTags + Receipts + Associations
        + Ehrs + DirectoryLinks + SubjectLinks;

    private static int NonNegative(int value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? name = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value, name);
        return value;
    }
}
