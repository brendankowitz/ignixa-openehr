// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application;

/// <summary>
/// Why a request failed (C-API@1). The Api maps each case to an HTTP status, plus headers and the
/// <c>{message, code, errors[]}</c> body. The hierarchy is closed: only the nested records derive from it. Messages name
/// the field and the rule that failed, never a value the client submitted.
/// </summary>
/// <remarks>
/// <para>
/// The status depends on the endpoint as well as the case, because the same store outcome means different things to a
/// request with an <c>If-Match</c> precondition and to one without. Endpoints are relative to the tenant's openEHR base;
/// every case not listed for an endpoint cannot occur there.
/// </para>
/// <list type="table">
/// <listheader><term>Endpoint</term><description>Case: status (headers)</description></listheader>
/// <item>
/// <term>any endpoint under <c>/ehr/{ehr_id}</c></term>
/// <description><see cref="EhrNotFound"/>: 404. <see cref="Invalid"/>: 400. <see cref="NotSupported"/>: 501.</description>
/// </item>
/// <item>
/// <term><c>POST /ehr</c>, <c>PUT /ehr/{ehr_id}</c></term>
/// <description>
/// <see cref="AlreadyExists"/> (the EHR id is taken, or the subject already has an EHR): 409.
/// </description>
/// </item>
/// <item>
/// <term><c>GET /ehr/{ehr_id}</c>, <c>GET /ehr?subject_id=...&amp;subject_namespace=...</c></term>
/// <description><see cref="NotFound"/> (no EHR for the subject): 404.</description>
/// </item>
/// <item>
/// <term><c>PUT /ehr/{ehr_id}/ehr_status</c> (<c>If-Match</c>)</term>
/// <description>
/// <see cref="VersionConflict"/> (stale <c>If-Match</c>): 412, <c>ETag</c> = latest version uid.
/// <see cref="AlreadyExists"/> (another EHR has the subject): 409. Allowed when the EHR is not modifiable.
/// </description>
/// </item>
/// <item>
/// <term><c>POST /ehr/{ehr_id}/composition</c></term>
/// <description><see cref="NotModifiable"/>: 409. <see cref="AlreadyExists"/>: 409.</description>
/// </item>
/// <item>
/// <term><c>PUT /ehr/{ehr_id}/composition/{versioned_object_uid}</c> (<c>If-Match</c>)</term>
/// <description>
/// <see cref="VersionConflict"/> (stale <c>If-Match</c>): 412, <c>ETag</c> = latest version uid.
/// <see cref="NotFound"/>: 404. <see cref="NotModifiable"/>: 409.
/// </description>
/// </item>
/// <item>
/// <term><c>DELETE /ehr/{ehr_id}/composition/{preceding_version_uid}</c></term>
/// <description>
/// <see cref="NotLatest"/> (the uid is not the latest version, even when the latest is a deletion): 409, <c>ETag</c> =
/// latest version uid. <see cref="Invalid"/> (the latest version is already a deletion): 400. <see cref="NotFound"/>:
/// 404. <see cref="NotModifiable"/>: 409.
/// </description>
/// </item>
/// <item>
/// <term><c>POST /ehr/{ehr_id}/contribution</c> (no <c>If-Match</c>)</term>
/// <description>
/// <see cref="VersionConflict"/> or <see cref="NotLatest"/> (a version's <c>preceding_version_uid</c> is not the latest):
/// 409, not 412, since the request carries no precondition header. <see cref="AlreadyExists"/> (the contribution uid is
/// already used, or another EHR has the subject): 409. <see cref="NotFound"/>: 404. <see cref="NotModifiable"/>: 409.
/// </description>
/// </item>
/// <item>
/// <term>
/// <c>GET /ehr/{ehr_id}/composition/{uid_based_id}</c>, <c>GET /ehr/{ehr_id}/ehr_status</c>,
/// <c>GET /ehr/{ehr_id}/contribution/{uid}</c>, <c>GET /ehr/{ehr_id}/versioned_composition/{uid}[/...]</c>,
/// <c>GET /ehr/{ehr_id}/versioned_ehr_status[/...]</c>
/// </term>
/// <description>
/// <see cref="NotFound"/>: 404. Reading a deleted version is not a problem: only the COMPOSITION resource read
/// (<c>GET /ehr/{ehr_id}/composition/{uid_based_id}</c>, with or without <c>version_at_time</c>) answers it 204 with no
/// body; the versioned reads (<c>GET .../versioned_composition/{uid}/version[/{version_uid}]</c> and
/// <c>GET .../versioned_ehr_status/version[/{version_uid}]</c>) answer 200 with the deleted VERSION (lifecycle state 523
/// and its commit audit). See <see cref="Versioning.VersionView.IsDeleted"/>.
/// </description>
/// </item>
/// </list>
/// </remarks>
public abstract record OpenEhrProblem
{
    private OpenEhrProblem()
    {
    }

    /// <summary>The EHR does not exist in the tenant. HTTP 404 on every endpoint.</summary>
    public sealed record EhrNotFound(Guid EhrId) : OpenEhrProblem;

    /// <summary>
    /// A composition, version, contribution, versioned object or subject's EHR does not exist. HTTP 404 on every
    /// endpoint.
    /// </summary>
    public sealed record NotFound(string Message) : OpenEhrProblem;

    /// <summary>
    /// The EHR id is taken, the subject already has an EHR, the contribution uid is already used in the tenant, or the
    /// versioned object exists. HTTP 409 on every endpoint.
    /// </summary>
    public sealed record AlreadyExists(string Message) : OpenEhrProblem;

    /// <summary>
    /// An update's preceding version is not the latest. <paramref name="LatestVersionUid"/> is the latest version. On a
    /// direct update with <c>If-Match</c> (<c>PUT .../composition/{versioned_object_uid}</c>,
    /// <c>PUT .../ehr_status</c>): HTTP 412 with the <c>ETag</c> set to <paramref name="LatestVersionUid"/>. On a
    /// contribution POST, which has no <c>If-Match</c>: HTTP 409.
    /// </summary>
    public sealed record VersionConflict(ObjectVersionId LatestVersionUid, string Message) : OpenEhrProblem;

    /// <summary>
    /// A delete's preceding version is not the latest (also when the latest is itself a deletion).
    /// <paramref name="LatestVersionUid"/> is the latest version. On <c>DELETE .../composition/{preceding_version_uid}</c>:
    /// HTTP 409 with the <c>ETag</c> set to <paramref name="LatestVersionUid"/>. On a contribution POST: HTTP 409.
    /// </summary>
    public sealed record NotLatest(ObjectVersionId LatestVersionUid, string Message) : OpenEhrProblem;

    /// <summary>
    /// The EHR's EHR_STATUS has <c>is_modifiable</c> false, so its compositions cannot change (its EHR_STATUS still can).
    /// HTTP 409 on every endpoint that writes a composition.
    /// </summary>
    public sealed record NotModifiable(Guid EhrId) : OpenEhrProblem;

    /// <summary>
    /// The request is malformed or contradicts itself (for example a change type that contradicts the operation,
    /// content of the wrong kind, or a delete of a composition whose latest version is already a deletion). HTTP 400 on
    /// every endpoint; <paramref name="Errors"/> become the body's <c>errors</c>.
    /// </summary>
    public sealed record Invalid(IReadOnlyList<string> Errors) : OpenEhrProblem;

    /// <summary>The server does not support the request. HTTP 501 on every endpoint.</summary>
    public sealed record NotSupported(string Message) : OpenEhrProblem;
}
