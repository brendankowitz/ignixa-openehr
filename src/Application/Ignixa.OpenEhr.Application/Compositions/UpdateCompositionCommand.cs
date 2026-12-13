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
/// Commits a new version of a composition (<c>PUT /ehr/{ehr_id}/composition/{versioned_object_uid}</c>, <c>If-Match</c> =
/// <paramref name="PrecedingVersionUid"/>). Updating a deleted composition restores it. The handler commits its own
/// copy of <paramref name="Composition"/> with <c>uid</c> set to the version uid. The caller's object is not changed;
/// the committed content is <see cref="VersionView.Data"/>.
/// </summary>
public sealed record UpdateCompositionCommand(
    TenantId TenantId,
    Guid EhrId,
    Guid VersionedObjectUid,
    ObjectVersionId PrecedingVersionUid,
    Composition Composition,
    AuditInput Audit) : IRequest<OpenEhrResult<VersionView>>;