// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// Commits a contribution of one or more versions (<c>POST /ehr/{ehr_id}/contribution</c>) all or nothing: every
/// version is validated first, and any failure rejects the whole contribution. <paramref name="Audit"/> is the
/// contribution's own audit; its change type defaults to 249 (creation).
/// </summary>
public sealed record CommitContributionCommand(
    TenantId TenantId,
    Guid EhrId,
    IReadOnlyList<ContributionVersionInput> Versions,
    AuditInput Audit) : IRequest<OpenEhrResult<ContributionView>>;