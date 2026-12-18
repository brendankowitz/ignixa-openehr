// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Tags;

/// <summary>
/// What an ITEM_TAG is attached to: a VERSIONED_OBJECT (<see cref="VersionUid"/> null: the container of all versions of
/// one composition or EHR_STATUS) or one VERSION of it. The two are independent: tags on the container are not tags of
/// any version, and tags on a version stay on that version when the object gets a new one.
/// </summary>
/// <remarks>
/// <see cref="VersionUid"/> is the canonical OBJECT_VERSION_ID text of a trunk version, whose object id is
/// <see cref="VersionedObjectUid"/> in lower-case <c>D</c> form, the only form the server stores. A target is a name
/// only: it says nothing about whether the object or version exists, which the store checks.
/// </remarks>
public sealed record ItemTagTarget
{
    /// <summary>Initializes a new instance of the <see cref="ItemTagTarget"/> class.</summary>
    /// <param name="kind">The kind of the versioned object: <see cref="VersionedObjectKind.Composition"/> or <see cref="VersionedObjectKind.EhrStatus"/>.</param>
    /// <param name="versionedObjectUid">The versioned object uid.</param>
    /// <param name="versionUid">The version uid text, or null to name the versioned object itself.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="kind"/> is neither a composition nor an EHR_STATUS (the tag API tags no other kind, a FOLDER
    /// included); or <paramref name="versionUid"/> is not a trunk OBJECT_VERSION_ID whose
    /// object id is <paramref name="versionedObjectUid"/> in lower-case <c>D</c> form.
    /// </exception>
    public ItemTagTarget(VersionedObjectKind kind, Guid versionedObjectUid, string? versionUid = null)
    {
        if (kind is not (VersionedObjectKind.Composition or VersionedObjectKind.EhrStatus))
        {
            throw new ArgumentException("The kind is not a taggable versioned object kind (a composition or an EHR_STATUS).", nameof(kind));
        }

        if (versionUid is not null
            && !(ObjectVersionId.TryParse(versionUid, out ObjectVersionId? parsed)
                && !parsed.IsBranch
                && string.Equals(parsed.ObjectIdPart, versionedObjectUid.ToString("D"), StringComparison.Ordinal)))
        {
            throw new ArgumentException(
                "The version uid is not a trunk OBJECT_VERSION_ID of the versioned object, with its object id in lower-case D form.",
                nameof(versionUid));
        }

        Kind = kind;
        VersionedObjectUid = versionedObjectUid;
        VersionUid = versionUid;
    }

    /// <summary>Gets the kind of the versioned object.</summary>
    public VersionedObjectKind Kind { get; }

    /// <summary>Gets the versioned object uid: of the tagged object, or of the object the tagged version belongs to.</summary>
    public Guid VersionedObjectUid { get; }

    /// <summary>Gets the version uid text, or null when the target is the versioned object itself.</summary>
    public string? VersionUid { get; }

    /// <summary>Gets the trunk version number of <see cref="VersionUid"/>, or null when the target is the versioned object.</summary>
    public int? TrunkVersion => VersionUid is null ? null : ObjectVersionId.Parse(VersionUid).TrunkVersion;
}
