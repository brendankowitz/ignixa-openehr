// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// One ORIGINAL_VERSION of a composition or EHR_STATUS. A deleted version (<see cref="IsDeleted"/>) has no
/// <see cref="Data"/>; reading it is a success that the Api answers with 204.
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
    /// <summary>Gets a value indicating whether this version marks its object deleted.</summary>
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