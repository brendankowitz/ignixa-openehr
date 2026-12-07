// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Why a request failed (C-API@1). The Api maps each case to the HTTP status named on it, plus headers and the
/// <c>{message, code, errors[]}</c> body. The hierarchy is closed: only the nested records derive from it.
/// </summary>
public abstract record OpenEhrProblem
{
    private OpenEhrProblem()
    {
    }

    /// <summary>The EHR does not exist in the tenant. HTTP 404.</summary>
    public sealed record EhrNotFound(Guid EhrId) : OpenEhrProblem;

    /// <summary>A composition, version, contribution or versioned object does not exist. HTTP 404.</summary>
    public sealed record NotFound(string Message) : OpenEhrProblem;

    /// <summary>The EHR id is taken, the subject already has an EHR, or the versioned object exists. HTTP 409.</summary>
    public sealed record AlreadyExists(string Message) : OpenEhrProblem;

    /// <summary>
    /// An update's preceding version is not the latest. HTTP 412, with the <c>ETag</c> set to
    /// <paramref name="LatestVersionUid"/> when it is known.
    /// </summary>
    public sealed record VersionConflict(ObjectVersionId? LatestVersionUid, string Message) : OpenEhrProblem;

    /// <summary>
    /// A delete's preceding version is not the latest (also when the latest is itself a deletion). HTTP 409, with the
    /// <c>ETag</c> set to <paramref name="LatestVersionUid"/>.
    /// </summary>
    public sealed record NotLatest(ObjectVersionId LatestVersionUid, string Message) : OpenEhrProblem;

    /// <summary>The EHR's EHR_STATUS has <c>is_modifiable</c> false, so its compositions cannot change. HTTP 409.</summary>
    public sealed record NotModifiable(Guid EhrId) : OpenEhrProblem;

    /// <summary>
    /// The request is malformed or contradicts itself (for example a change type that contradicts the operation,
    /// content of the wrong kind, or a delete of a composition whose latest version is already a deletion). HTTP 400;
    /// <paramref name="Errors"/> become the body's <c>errors</c>.
    /// </summary>
    public sealed record Invalid(IReadOnlyList<string> Errors) : OpenEhrProblem;

    /// <summary>The server does not support the request. HTTP 501.</summary>
    public sealed record NotSupported(string Message) : OpenEhrProblem;
}
