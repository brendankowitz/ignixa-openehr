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
/// A contribution as held in memory; the audit is canonical JSON and the version uids text (see
/// <see cref="StoredVersion"/>), each with the kind of its versioned object.
/// </summary>
internal sealed record StoredContribution(
    Guid Uid,
    Guid EhrId,
    string AuditJson,
    IReadOnlyList<(string Uid, VersionedObjectKind Kind)> Versions,
    DateTimeOffset TimeCommitted)
{
    public static StoredContribution From(ContributionWrite write, IReadOnlyList<StoredVersion> versions) =>
        new(
            write.Uid,
            write.EhrId,
            OpenEhrJson.Serialize(write.Audit),
            versions.Select(v => (v.Uid, v.Kind)).ToArray(),
            write.TimeCommitted);

    public ContributionRecord ToRecord() =>
        new(
            Uid,
            EhrId,
            OpenEhrJson.Deserialize<AuditDetails>(AuditJson),
            Versions.Select(v => new ContributionVersionRef(ObjectVersionId.Parse(v.Uid), v.Kind)).ToArray(),
            TimeCommitted);
}
