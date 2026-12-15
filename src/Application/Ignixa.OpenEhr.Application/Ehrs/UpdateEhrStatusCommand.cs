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
/// Commits a new EHR_STATUS version (<c>PUT /ehr/{ehr_id}/ehr_status</c>, <c>If-Match</c> =
/// <paramref name="PrecedingVersionUid"/>) and moves the EHR's subject link to the new subject. Allowed even when the
/// current status is not modifiable. The handler commits its own copy of <paramref name="EhrStatus"/> with <c>uid</c>
/// set to the version uid. An EHR_STATUS without a <c>subject</c>, which the RM makes mandatory, is
/// <see cref="OpenEhrProblem.Invalid"/> (nothing defaults it). The caller's object is not changed; the
/// committed content is <see cref="VersionView.Data"/>.
/// </summary>
public sealed record UpdateEhrStatusCommand(
    TenantId TenantId,
    Guid EhrId,
    ObjectVersionId PrecedingVersionUid,
    EhrStatus EhrStatus,
    AuditInput Audit) : IRequest<OpenEhrResult<VersionView>>;