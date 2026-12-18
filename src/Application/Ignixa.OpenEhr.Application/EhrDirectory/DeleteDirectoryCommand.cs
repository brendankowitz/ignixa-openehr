// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// Deletes the EHR's directory (<c>DELETE /ehr/{ehr_id}/directory</c>, <c>If-Match</c> =
/// <paramref name="IfMatchVersionUid"/>) by committing a deleted version after it, which must be the latest. Unlike a
/// composition delete, a stale <c>If-Match</c> (or one naming a version of another object) is
/// <see cref="OpenEhrProblem.VersionConflict"/> carrying the latest version uid, which ITS-REST answers 412 with that
/// <c>ETag</c> on this route, never <see cref="OpenEhrProblem.NotLatest"/>. A directory whose latest version is already a
/// deletion is <see cref="OpenEhrProblem.Invalid"/> ("The directory is already deleted.", 400), as for a composition. The
/// directory stays the EHR's: a later update restores it, and a create is still refused. The result is the deleted
/// version (no <see cref="VersionView.Data"/>).
/// </summary>
public sealed record DeleteDirectoryCommand(TenantId TenantId, Guid EhrId, string IfMatchVersionUid, AuditInput Audit)
    : IRequest<OpenEhrResult<VersionView>>;
