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
/// builds fresh instances. <see cref="EhrIsModifiable"/> (the EHR_STATUS <c>is_modifiable</c>, false for compositions)
/// and <see cref="Subject"/> (the subject the status names, null for compositions) are read from the stored JSON
/// itself, not from the writer's data object, which the caller may still change: the modifiability check, the subject
/// uniqueness check and the subject link therefore always agree with the status that is stored.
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
    string? DataJson,
    bool EhrIsModifiable,
    SubjectKey? Subject)
{
    /// <summary>Captures <paramref name="write"/> as part of the contribution <paramref name="contributionUid"/>.</summary>
    /// <exception cref="OpenEhrJsonException">The audit or data has no canonical JSON form.</exception>
    /// <exception cref="ArgumentException">
    /// The status was changed after the write was built so that its subject external reference lacks a namespace or
    /// id value.
    /// </exception>
    public static StoredVersion From(Guid contributionUid, Guid ehrId, VersionWrite write)
    {
        // The data is read once and serialised once; everything else about it is read back from that JSON.
        Locatable? data = write.Data;
        string? dataJson = data is null ? null : OpenEhrJson.Serialize(data);
        EhrStatus? status = write.Kind == VersionedObjectKind.EhrStatus && dataJson is not null
            ? OpenEhrJson.Deserialize<EhrStatus>(dataJson)
            : null;
        SubjectKey? subject = null;
        if (status is not null && !SubjectKey.TryFromEhrStatus(status, out subject))
        {
            throw new ArgumentException(
                "The EHR_STATUS subject external reference was changed after the write was built and no longer has both a namespace and an id value.",
                nameof(write));
        }

        return new(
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
            dataJson,
            status is { IsModifiable: true },
            subject);
    }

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
