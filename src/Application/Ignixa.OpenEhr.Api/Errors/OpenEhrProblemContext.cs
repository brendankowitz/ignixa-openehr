// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>
/// What the endpoint that received a problem asked of the store, which decides the status and headers of some problems
/// (see <see cref="OpenEhrProblemResults"/>).
/// </summary>
public enum OpenEhrProblemContext
{
    /// <summary>No precondition header and not a direct delete: reads, creates and contribution commits.</summary>
    None,

    /// <summary>
    /// A direct update guarded by <c>If-Match</c> (<c>PUT .../composition/{versioned_object_uid}</c>,
    /// <c>PUT .../ehr_status</c>): a stale precondition is 412 with the latest version as the <c>ETag</c>.
    /// </summary>
    IfMatchUpdate,

    /// <summary>
    /// A direct delete (<c>DELETE .../composition/{preceding_version_uid}</c>): a preceding version that is not the latest
    /// is 409 with the latest version as the <c>ETag</c>.
    /// </summary>
    DirectDelete,
}
