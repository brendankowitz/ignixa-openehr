// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// One ORIGINAL_VERSION of a composition, EHR_STATUS or directory FOLDER. A deleted version (<see cref="IsDeleted"/>) has no
/// <see cref="Data"/>; reading it is a success, not a problem, and how the Api answers it depends on the endpoint (see
/// <see cref="IsDeleted"/>).
/// </summary>
public sealed record VersionView(
    ObjectVersionId Uid,
    ObjectVersionId? PrecedingVersionUid,
    Guid ContributionUid,
    AuditDetails CommitAudit,
    string LifecycleState,
    DateTimeOffset TimeCommitted,
    Locatable? Data)
{
    /// <summary>
    /// Gets a value indicating whether this version marks its object deleted (lifecycle state 523, no
    /// <see cref="Data"/>). Only the COMPOSITION resource read, <c>GET /ehr/{ehr_id}/composition/{uid_based_id}</c> (with
    /// or without <c>version_at_time</c>), answers such a version 204 with no body. The versioned reads,
    /// <c>GET /ehr/{ehr_id}/versioned_composition/{uid}/version[/{version_uid}]</c> and
    /// <c>GET /ehr/{ehr_id}/versioned_ehr_status/version[/{version_uid}]</c>, answer 200 with the deleted VERSION: its
    /// uid, lifecycle state 523 and <see cref="CommitAudit"/>. FHIR <c>$tofhir</c>, which reads a composition as the
    /// resource read does, answers it 404, since there is no content to convert. The full mapping is on
    /// <see cref="OpenEhrProblem"/>.
    /// </summary>
    public bool IsDeleted => LifecycleState == OpenEhrTerms.LifecycleDeleted;

    internal static VersionView From(VersionRecord version) =>
        new(
            version.Uid,
            version.PrecedingVersionUid,
            version.ContributionUid,
            version.CommitAudit,
            version.LifecycleState,
            version.TimeCommitted,
            version.Data);

    internal static VersionView From(VersionWrite write, Guid contributionUid) =>
        new(
            write.Uid,
            write.ExpectedPrecedingVersionUid,
            contributionUid,
            write.CommitAudit,
            write.LifecycleState,
            write.TimeCommitted,
            write.Data);
}