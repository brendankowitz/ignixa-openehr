// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// What the endpoint that received a problem asked of the store, and what its ITS-REST response set allows, which decide
/// the status and headers of some problems (see <see cref="OpenEhrProblemResults"/>). Each flag governs one kind of
/// problem, so an endpoint combines the facts that hold for it.
/// </summary>
[Flags]
public enum OpenEhrProblemContext
{
    /// <summary>
    /// None of the facts below (no precondition header, not a direct delete, <c>Unprocessable</c> is 422): every endpoint
    /// not named on another flag, such as reads and the composition create.
    /// </summary>
    None = 0,

    /// <summary>
    /// A change guarded by <c>If-Match</c> (composition and EHR_STATUS updates, directory update or delete):
    /// a stale precondition is 412 with the latest version as the <c>ETag</c>.
    /// </summary>
    IfMatchUpdate = 1,

    /// <summary>
    /// A direct delete (<c>DELETE .../composition/{preceding_version_uid}</c>): a preceding version that is not the latest
    /// is 409 with the latest version as the <c>ETag</c>.
    /// </summary>
    DirectDelete = 2,

    /// <summary>
    /// The endpoint's ITS-REST response set lists 400 but no 422 (<c>POST /ehr</c>, <c>PUT /ehr/{ehr_id}</c>,
    /// <c>PUT .../ehr_status</c>, <c>POST .../contribution</c>; <c>ehr-validation.openapi.yaml</c> at <c>9d25ea78</c>):
    /// content that is not acceptable is 400, with the same message and errors as the 422 elsewhere.
    /// </summary>
    UnprocessableAsBadRequest = 4,

    /// <summary>A DIRECTORY write: a non-modifiable EHR is 409 with directory-specific wording.</summary>
    DirectoryChange = 8,
}
