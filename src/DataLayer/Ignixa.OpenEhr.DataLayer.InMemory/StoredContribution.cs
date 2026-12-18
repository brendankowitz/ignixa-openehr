// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// A contribution as held in memory; the audit is canonical JSON and the version uids text (see
/// <see cref="StoredVersion"/>), each with the kind of its versioned object. <see cref="IngestedSource"/> is the
/// provenance of a FHIR source ingested without a version id (<see cref="ContributionWrite.IngestedSource"/>), kept so a
/// physical delete can find and tombstone it; a purge that trims the contribution clears it with the removed versions,
/// as it removes the receipt of a trimmed contribution.
/// </summary>
internal sealed record StoredContribution(
    Guid Uid,
    Guid EhrId,
    string AuditJson,
    IReadOnlyList<(string Uid, VersionedObjectKind Kind)> Versions,
    DateTimeOffset TimeCommitted,
    SourceResourceKey? IngestedSource)
{
    /// <summary>
    /// Captures <paramref name="write"/> with its already captured <paramref name="versions"/>. The caller's audit is
    /// read here, once, so a commit calls this with the version captures, before its first precondition check; the
    /// audit's time_committed is checked on that capture.
    /// </summary>
    /// <exception cref="OpenEhrJsonException">The audit has no canonical JSON form.</exception>
    /// <exception cref="ArgumentException">
    /// The captured audit's time_committed does not name <see cref="ContributionWrite.TimeCommitted"/>
    /// (<see cref="AuditTimeCommitted.Matches"/>).
    /// </exception>
    public static StoredContribution From(ContributionWrite write, IReadOnlyList<StoredVersion> versions)
    {
        string auditJson = OpenEhrJson.Serialize(write.Audit);
        if (!AuditTimeCommitted.Matches(OpenEhrJson.Deserialize<AuditDetails>(auditJson), write.TimeCommitted))
        {
            throw new ArgumentException(
                "The contribution audit's time_committed does not name the contribution's TimeCommitted to the millisecond.",
                nameof(write));
        }

        return new(
            write.Uid,
            write.EhrId,
            auditJson,
            versions.Select(v => (v.Uid, v.Kind)).ToArray(),
            write.TimeCommitted,
            write.IngestedSource);
    }

    public ContributionRecord ToRecord() =>
        new(
            Uid,
            EhrId,
            OpenEhrJson.Deserialize<AuditDetails>(AuditJson),
            Versions.Select(v => new ContributionVersionRef(ObjectVersionId.Parse(v.Uid), v.Kind)).ToArray(),
            TimeCommitted);
}
