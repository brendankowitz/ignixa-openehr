// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The trunk version a planned update or delete says is the latest, read once while planning: its canonical uid (see
/// <see cref="CanonicalVersionUid"/>), the versioned object it names and its trunk version number. Deriving the next
/// version's uid (<see cref="Next"/>) uses these parts, so it never reparses <see cref="Uid"/>.
/// </summary>
internal sealed class PrecedingVersion
{
    private PrecedingVersion(ObjectVersionId uid, Guid objectUid, int trunkVersion)
    {
        Uid = uid;
        ObjectUid = objectUid;
        TrunkVersion = trunkVersion;
    }

    /// <summary>Gets the canonical uid, the plan's own copy, which the store compares ordinally.</summary>
    public ObjectVersionId Uid { get; }

    /// <summary>Gets the versioned object <see cref="Uid"/> names.</summary>
    public Guid ObjectUid { get; }

    /// <summary>Gets the trunk version number of <see cref="Uid"/>.</summary>
    public int TrunkVersion { get; }

    /// <summary>Reads the trunk version <paramref name="parsed"/> of the object <paramref name="objectUid"/> it names.</summary>
    public static PrecedingVersion Of(Guid objectUid, ObjectVersionId parsed)
    {
        ObjectVersionId uid = CanonicalVersionUid.Of(objectUid, parsed);
        return new PrecedingVersion(uid, objectUid, uid.TrunkVersion);
    }

    /// <summary>
    /// Returns the uid of the version after this one when <paramref name="systemId"/> creates it, or null when this is
    /// trunk version <see cref="int.MaxValue"/>, which no version can follow.
    /// </summary>
    public ObjectVersionId? Next(string systemId) => TrunkVersion == int.MaxValue
        ? null
        : ObjectVersionId.Create(ObjectUid.ToString("D"), systemId, TrunkVersion + 1);
}
