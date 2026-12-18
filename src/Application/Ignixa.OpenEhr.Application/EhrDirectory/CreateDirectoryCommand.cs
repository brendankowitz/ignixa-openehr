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
/// Creates the EHR's directory (<c>POST /ehr/{ehr_id}/directory</c>) as version 1 of a new FOLDER versioned object. An
/// EHR has at most one directory, so a second create is <see cref="OpenEhrProblem.AlreadyExists"/> (409), also when the
/// directory's latest version is a deletion (an update restores it). The handler commits its own copy of
/// <paramref name="Folder"/> with <c>uid</c> set to the version uid, whatever uid it carried; the caller's object is not
/// changed, and the committed content is <see cref="VersionView.Data"/>.
/// </summary>
public sealed record CreateDirectoryCommand(TenantId TenantId, Guid EhrId, Folder Folder, AuditInput Audit)
    : IRequest<OpenEhrResult<VersionView>>;
