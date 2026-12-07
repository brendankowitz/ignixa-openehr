// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain;

/// <summary>A CONTRIBUTION as stored: the audit and the versions it committed, in commit order, with their kinds.</summary>
public sealed record ContributionRecord(
    Guid Uid,
    Guid EhrId,
    AuditDetails Audit,
    IReadOnlyList<ContributionVersionRef> Versions,
    DateTimeOffset TimeCommitted);
