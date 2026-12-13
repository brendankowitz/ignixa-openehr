// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>Gets the EHR whose EHR_STATUS subject is <paramref name="Subject"/> (<c>GET /ehr?subject_id&amp;subject_namespace</c>).</summary>
public sealed record GetEhrBySubjectQuery(TenantId TenantId, SubjectKey Subject) : IRequest<OpenEhrResult<EhrView>>;