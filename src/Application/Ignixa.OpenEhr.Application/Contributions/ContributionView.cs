// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// A CONTRIBUTION: its audit, when it was committed and the versions it committed, in commit order. Each version
/// carries the kind of its versioned object, so the Api can render each <c>versions[]</c> OBJECT_REF as ITS-REST does:
/// <c>id</c> the version uid (an OBJECT_VERSION_ID), <c>namespace</c> <c>local</c> and <c>type</c> the type of the
/// versioned content, <c>COMPOSITION</c>, <c>EHR_STATUS</c> or <c>FOLDER</c>, not the VERSIONED_* container type (see
/// <see cref="ContributionVersionRef"/>).
/// </summary>
/// <param name="TimeCommitted">The commit instant, the instant the audit's <c>time_committed</c> renders.</param>
public sealed record ContributionView(
    Guid Uid,
    Guid EhrId,
    AuditDetails Audit,
    IReadOnlyList<ContributionVersionRef> Versions,
    DateTimeOffset TimeCommitted)
{
    internal static ContributionView From(ContributionRecord record) =>
        new(record.Uid, record.EhrId, record.Audit, record.Versions, record.TimeCommitted);
}
