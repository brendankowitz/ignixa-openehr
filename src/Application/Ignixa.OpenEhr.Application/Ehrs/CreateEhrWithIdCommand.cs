// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>
/// Creates an EHR with the given id (<c>PUT /ehr/{ehr_id}</c>); otherwise as <see cref="CreateEhrCommand"/>. A nil
/// <c>EhrId</c> is <see cref="OpenEhrProblem.Invalid"/> (400) on its own: it is rejected before the
/// EHR_STATUS and audit are planned, so their errors are not listed with it. A supplied status without a <c>subject</c>
/// is Invalid too, and the EHR id stays free.
/// </summary>
public sealed record CreateEhrWithIdCommand(TenantId TenantId, Guid EhrId, EhrStatus? EhrStatus, AuditInput Audit)
    : IRequest<OpenEhrResult<EhrView>>;