// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Deletes a composition (<c>DELETE /ehr/{ehr_id}/composition/{preceding_version_uid}</c>) by committing a deleted
/// version after <paramref name="PrecedingVersionUid"/>, which must be the latest.
/// </summary>
public sealed record DeleteCompositionCommand(TenantId TenantId, Guid EhrId, ObjectVersionId PrecedingVersionUid, AuditInput Audit)
    : IRequest<OpenEhrResult<VersionView>>;