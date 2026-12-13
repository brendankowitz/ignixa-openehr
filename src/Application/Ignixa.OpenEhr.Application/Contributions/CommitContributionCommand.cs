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
/// contribution's own audit; its change type defaults to 249 (creation). Its <c>system_id</c> and
/// <c>time_committed</c> are always the server's: the tenant's system id is stamped even where the openEHR REST API
/// would let a client send one, so there is no system id input. <paramref name="ContributionUid"/> is the uid the client
/// gives the contribution (a new one is generated when null); it must not be the nil UUID, and a uid already used in
/// the tenant, by any of its EHRs, is <see cref="OpenEhrProblem.AlreadyExists"/>. That takes precedence over the version
/// preconditions (a version conflict, a preceding version that is not the latest, a missing versioned object): a replay
/// of a committed command is AlreadyExists, not a conflict with the versions it committed, even when it overlaps the
/// command it replays. Invalid input detected while planning is still reported first: a request error, or else a content
/// error (<see cref="OpenEhrProblem.Unprocessable"/>, a COMPOSITION that does not conform to its provisioned template
/// included), is answered before the contribution uid is looked
/// up, and the store-dependent preconditions after it (see <see cref="OpenEhrProblem"/> for the phases, and for what
/// planning does and does not detect). A version whose <c>preceding_version_uid</c> is not the
/// latest is <see cref="OpenEhrProblem.VersionConflict"/> (an update) or <see cref="OpenEhrProblem.NotLatest"/> (a
/// delete), and both are HTTP 409 for this endpoint: it has no <c>If-Match</c>, so 412 never applies (see
/// <see cref="OpenEhrProblem"/>).
/// </summary>
public sealed record CommitContributionCommand(
    TenantId TenantId,
    Guid EhrId,
    IReadOnlyList<ContributionVersionInput> Versions,
    AuditInput Audit,
    Guid? ContributionUid = null) : IRequest<OpenEhrResult<ContributionView>>;
