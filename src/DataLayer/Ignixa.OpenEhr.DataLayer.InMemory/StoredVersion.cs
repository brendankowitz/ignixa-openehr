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
/// builds fresh instances. <see cref="EhrIsModifiable"/> (the EHR_STATUS <c>is_modifiable</c>, false for compositions),
/// <see cref="Subject"/> (the subject the status names, null for compositions) and <see cref="SubjectLink"/> (its whole
/// link, <see cref="SubjectLinkIdentity.TryFromEhrStatus"/>; null for compositions) are read from the stored JSON
/// itself, not from the writer's data object, which the caller may still change: the modifiability check, the subject
/// uniqueness check and the subject link therefore always agree with the status that is stored. The same snapshot's
/// root uid must be the version uid (<see cref="From"/>), so the stored content and the version index name one identity.
/// <see cref="TemplateId"/> (a COMPOSITION's <c>archetype_details.template_id</c>, null for an EHR_STATUS, a deletion or a
/// composition naming none) is read from the same snapshot, so the template references the store counts are the ones
/// its stored content names.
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
    SubjectKey? Subject,
    SubjectLinkIdentity? SubjectLink,
    string? TemplateId)
{
    /// <summary>Captures <paramref name="write"/> as part of the contribution <paramref name="contributionUid"/>.</summary>
    /// <exception cref="OpenEhrJsonException">The audit or data has no canonical JSON form.</exception>
    /// <exception cref="ArgumentException">
    /// The data's root uid, as captured, is not an OBJECT_VERSION_ID equal to the version uid; the captured commit audit's
    /// time_committed does not name <see cref="VersionWrite.TimeCommitted"/> (<see cref="AuditTimeCommitted.Matches"/>);
    /// or the status was changed after the write was built so that its subject external reference lacks a namespace or
    /// id value.
    /// </exception>
    public static StoredVersion From(Guid contributionUid, Guid ehrId, VersionWrite write)
    {
        // The data is read once and serialised once; everything else about it is read back from that JSON.
        Locatable? data = write.Data;
        string? dataJson = data is null ? null : OpenEhrJson.Serialize(data);
        Locatable? snapshot = dataJson is null ? null : ReadData(write.Kind, dataJson);
        string uid = write.Uid.Value!;

        // The audit is read once too, and its time_committed checked on that capture, so the stored audit and the stored
        // TimeCommitted name one instant.
        string auditJson = OpenEhrJson.Serialize(write.CommitAudit);
        if (!AuditTimeCommitted.Matches(OpenEhrJson.Deserialize<AuditDetails>(auditJson), write.TimeCommitted))
        {
            throw new ArgumentException(
                "The commit audit's time_committed does not name the version's TimeCommitted to the millisecond.",
                nameof(write));
        }

        // ADR 2612: the stored content's uid is the version uid, so a reader of the content and of the version index
        // sees one identity. The caller stamps it; content that disagrees (or names none) is refused, not restamped.
        if (snapshot is not null
            && !(snapshot.Uid is ObjectVersionId contentUid && string.Equals(contentUid.Value, uid, StringComparison.Ordinal)))
        {
            throw new ArgumentException(
                "The data's root uid is not the version uid: it must be an OBJECT_VERSION_ID with the same value.",
                nameof(write));
        }

        EhrStatus? status = snapshot as EhrStatus;
        SubjectKey? subject = null;
        SubjectLinkIdentity? link = null;
        if (status is not null
            && !(SubjectKey.TryFromEhrStatus(status, out subject) && SubjectLinkIdentity.TryFromEhrStatus(status, out link)))
        {
            throw new ArgumentException(
                "The EHR_STATUS subject external reference was changed after the write was built and no longer has both a namespace and an id value.",
                nameof(write));
        }

        return new(
            uid,
            write.VersionedObjectUid,
            ehrId,
            write.Kind,
            write.Uid.TrunkVersion,
            write.ExpectedPrecedingVersionUid?.Value,
            contributionUid,
            auditJson,
            write.LifecycleState,
            write.TimeCommitted,
            dataJson,
            status is { IsModifiable: true },
            subject,
            link,
            (snapshot as Composition)?.ArchetypeDetails?.TemplateId?.Value);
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
            DataJson is null ? null : ReadData(Kind, DataJson));

    private static Locatable ReadData(VersionedObjectKind kind, string json) =>
        kind switch
        {
            VersionedObjectKind.Composition => OpenEhrJson.Deserialize<Composition>(json),
            VersionedObjectKind.EhrStatus => OpenEhrJson.Deserialize<EhrStatus>(json),
            VersionedObjectKind.Folder => OpenEhrJson.Deserialize<Folder>(json),
            _ => throw new InvalidOperationException("Unknown versioned object kind."),
        };
}
