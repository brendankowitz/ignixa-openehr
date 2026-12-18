// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// Commits a new version of the EHR's directory (<c>PUT /ehr/{ehr_id}/directory</c>, <c>If-Match</c> =
/// <paramref name="IfMatchVersionUid"/>, the version uid the client says is the latest). When that latest version is a
/// deletion, the update restores the directory: the same versioned object gets a new version with content. A stale
/// <c>If-Match</c>, or one naming a version of another object, is <see cref="OpenEhrProblem.VersionConflict"/> carrying
/// the latest version uid (412 with that <c>ETag</c>). The handler commits its own copy of <paramref name="Folder"/> with
/// <c>uid</c> set to the version uid; a <c>uid</c> the FOLDER carries must name the directory (as a COMPOSITION's names
/// its object on update). The caller's object is not changed; the committed content is <see cref="VersionView.Data"/>.
/// </summary>
public sealed record UpdateDirectoryCommand(
    TenantId TenantId,
    Guid EhrId,
    string IfMatchVersionUid,
    Folder Folder,
    AuditInput Audit) : IRequest<OpenEhrResult<VersionView>>;
