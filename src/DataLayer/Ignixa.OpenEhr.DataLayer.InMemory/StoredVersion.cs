// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// A version as held in memory. RM payloads (audit and data) are kept as canonical JSON and the version uid as text, so
/// neither the writer's objects nor a reader's objects can alias stored state: every <see cref="ToRecord"/> call
/// builds fresh instances.
/// </summary>
internal sealed record StoredVersion(
    string Uid,
    Guid VersionedObjectUid,
    Guid EhrId,
    VersionedObjectKind Kind,
    int Version,
    string? PrecedingUid,
    Guid ContributionUid,
    string AuditJson,
    string LifecycleState,
    DateTimeOffset TimeCommitted,
    string? DataJson)
{
    /// <summary>Captures <paramref name="write"/> as part of the contribution <paramref name="contributionUid"/>.</summary>
    /// <exception cref="OpenEhrJsonException">The audit or data has no canonical JSON form.</exception>
    public static StoredVersion From(Guid contributionUid, Guid ehrId, VersionWrite write) =>
        new(
            write.Uid.Value!,
            write.VersionedObjectUid,
            ehrId,
            write.Kind,
            write.Uid.TrunkVersion,
            write.ExpectedPrecedingVersionUid?.Value,
            contributionUid,
            OpenEhrJson.Serialize(write.CommitAudit),
            write.LifecycleState,
            write.TimeCommitted,
            write.Data is null ? null : OpenEhrJson.Serialize(write.Data));

    /// <summary>Builds a <see cref="VersionRecord"/> of fresh objects.</summary>
    public VersionRecord ToRecord() =>
        new(
            ObjectVersionId.Parse(Uid),
            VersionedObjectUid,
            EhrId,
            Kind,
            Version,
            PrecedingUid is null ? null : ObjectVersionId.Parse(PrecedingUid),
            ContributionUid,
            OpenEhrJson.Deserialize<AuditDetails>(AuditJson),
            LifecycleState,
            TimeCommitted,
            DataJson is null ? null : ReadData(DataJson));

    private Locatable ReadData(string json) =>
        Kind switch
        {
            VersionedObjectKind.Composition => OpenEhrJson.Deserialize<Composition>(json),
            VersionedObjectKind.EhrStatus => OpenEhrJson.Deserialize<EhrStatus>(json),
            _ => throw new InvalidOperationException($"Unknown versioned object kind {Kind}."),
        };
}
