// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// One version of an EHR's directory, as <see cref="GetDirectoryQuery"/> selects it, and the FOLDER the query's
/// <c>path</c> names in it. <see cref="Version"/> is always the directory's version (its uid, contribution, audit and root
/// FOLDER as <see cref="VersionView.Data"/>), whichever sub-folder <see cref="Folder"/> is, so the Api's <c>ETag</c> and
/// <c>Location</c> name the directory version.
/// </summary>
/// <param name="Version">The selected directory version.</param>
/// <param name="Folder">
/// The FOLDER at the query's path within <see cref="Version"/>'s content (the root for no path), part of the same copy; null
/// exactly when the version is a deletion.
/// </param>
public sealed record DirectoryView(VersionView Version, Folder? Folder)
{
    /// <summary>
    /// Gets a value indicating whether the selected version is a deletion: the latest version, or the one current at the
    /// requested time, deleted the directory. The Api answers it 204 with no body
    /// (<c>GET /ehr/{ehr_id}/directory[?version_at_time=...]</c>).
    /// </summary>
    public bool IsDeleted => Version.IsDeleted;
}
