// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>A CONTRIBUTION: its audit and the versions it committed, in commit order.</summary>
public sealed record ContributionView(
    Guid Uid,
    Guid EhrId,
    AuditDetails Audit,
    IReadOnlyList<ContributionVersionRef> Versions);