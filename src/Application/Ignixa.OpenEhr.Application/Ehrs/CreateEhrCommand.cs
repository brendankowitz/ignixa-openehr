// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>
/// Creates an EHR with a new id (<c>POST /ehr</c>): the EHR, its EHR_STATUS version 1 and the contribution, atomically.
/// Without <paramref name="EhrStatus"/> the default status is used (PARTY_SELF subject, queryable and modifiable). The
/// handler commits its own copy of a supplied status with <c>uid</c> set to the version uid. A supplied status without a
/// <c>subject</c>, which the RM makes mandatory, is <see cref="OpenEhrProblem.Invalid"/>: only an absent status is
/// defaulted. The caller's object is not changed; the committed content is the
/// <see cref="VersionView.Data"/> of <see cref="EhrView.EhrStatus"/>.
/// </summary>
public sealed record CreateEhrCommand(TenantId TenantId, EhrStatus? EhrStatus, AuditInput Audit)
    : IRequest<OpenEhrResult<EhrView>>;