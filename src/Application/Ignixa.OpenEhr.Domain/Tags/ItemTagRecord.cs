// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Tags;

/// <summary>
/// An ITEM_TAG as stored: <see cref="Tag"/> on <see cref="Target"/>, a versioned object or version of EHR
/// <see cref="EhrId"/> (the tag's <c>owner_id</c>).
/// </summary>
public sealed record ItemTagRecord
{
    /// <summary>
    /// The order in which stores return tags: by the target's versioned object uid (its lower-case <c>D</c> text, ordinal),
    /// then the versioned object's own tags before those of its versions, which follow by trunk version number, then by
    /// key (ordinal), then by target path (ordinal, no path first).
    /// </summary>
    public static readonly IComparer<ItemTagRecord> CanonicalOrder = Comparer<ItemTagRecord>.Create(Compare);

    /// <summary>Initializes a new instance of the <see cref="ItemTagRecord"/> class.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> or <paramref name="tag"/> is null.</exception>
    public ItemTagRecord(Guid ehrId, ItemTagTarget target, ItemTag tag)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(tag);
        EhrId = ehrId;
        Target = target;
        Tag = tag;
    }

    /// <summary>Gets the EHR the target belongs to: the tag's <c>owner_id</c>.</summary>
    public Guid EhrId { get; }

    /// <summary>Gets what the tag is attached to.</summary>
    public ItemTagTarget Target { get; }

    /// <summary>Gets the tag.</summary>
    public ItemTag Tag { get; }

    private static int Compare(ItemTagRecord? x, ItemTagRecord? y)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        int order = string.CompareOrdinal(x.Target.VersionedObjectUid.ToString("D"), y.Target.VersionedObjectUid.ToString("D"));
        order = order != 0 ? order : Nullable.Compare(x.Target.TrunkVersion, y.Target.TrunkVersion);
        order = order != 0 ? order : string.CompareOrdinal(x.Tag.Key, y.Tag.Key);
        return order != 0 ? order : string.CompareOrdinal(x.Tag.TargetPath, y.Tag.TargetPath);
    }
}
