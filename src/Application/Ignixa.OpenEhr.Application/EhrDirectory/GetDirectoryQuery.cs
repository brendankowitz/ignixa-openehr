// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// Gets a version of the EHR's directory, or a FOLDER within it: <c>GET /ehr/{ehr_id}/directory[?version_at_time=...&amp;path=...]</c>
/// (the latest version, or the one current at <paramref name="VersionAtTime"/>) and
/// <c>GET /ehr/{ehr_id}/directory/{version_uid}[?path=...]</c> (<paramref name="VersionUid"/>, that exact version).
/// <paramref name="Path"/> names a sub-folder by the values of the folder names from the root down, separated by <c>/</c>
/// (one leading and one trailing <c>/</c> are ignored; null, empty or <c>/</c> is the root), each compared ordinally. A
/// latest or at-time version that is a deletion is a success with <see cref="DirectoryView.IsDeleted"/> set (204), whatever
/// the path; an exact version uid that names a deletion is not found.
/// </summary>
public sealed record GetDirectoryQuery(
    TenantId TenantId,
    Guid EhrId,
    string? VersionUid,
    DateTimeOffset? VersionAtTime,
    string? Path) : IRequest<OpenEhrResult<DirectoryView>>;
