// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// A CONTRIBUTION: its audit, when it was committed and the versions it committed, in commit order. Each version
/// carries the kind of its versioned object, so the Api can render the OBJECT_REF type (VERSIONED_COMPOSITION or
/// VERSIONED_EHR_STATUS).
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
