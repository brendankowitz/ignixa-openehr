// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain;

/// <summary>A CONTRIBUTION as stored: the audit and the version uids it committed.</summary>
public sealed record ContributionRecord(
    Guid Uid,
    Guid EhrId,
    AuditDetails Audit,
    IReadOnlyList<ObjectVersionId> Versions,
    DateTimeOffset TimeCommitted);
