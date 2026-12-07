// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>
/// Creates an EHR with a new id (<c>POST /ehr</c>): the EHR, its EHR_STATUS version 1 and the contribution, atomically.
/// Without <paramref name="EhrStatus"/> the default status is used (PARTY_SELF subject, queryable and modifiable). The
/// handler takes ownership of a supplied status and sets its <c>uid</c> (and a missing <c>subject</c>).
/// </summary>
public sealed record CreateEhrCommand(TenantId TenantId, EhrStatus? EhrStatus, AuditInput Audit)
    : IRequest<OpenEhrResult<EhrView>>;