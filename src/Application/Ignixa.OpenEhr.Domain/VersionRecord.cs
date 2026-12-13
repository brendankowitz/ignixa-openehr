// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// One ORIGINAL_VERSION as stored. <paramref name="Version"/> is the trunk number of <paramref name="Uid"/>.
/// <paramref name="Data"/> is null for a deleted version. RM objects are owned by the caller after a read: stores
/// return fresh instances, so mutating them never changes stored state.
/// </summary>
public sealed record VersionRecord(
    ObjectVersionId Uid,
    Guid VersionedObjectUid,
    Guid EhrId,
    VersionedObjectKind Kind,
    int Version,
    ObjectVersionId? PrecedingVersionUid,
    Guid ContributionUid,
    AuditDetails CommitAudit,
    string LifecycleState,
    DateTimeOffset TimeCommitted,
    Locatable? Data)
{
    /// <summary>Gets a value indicating whether this version marks its object deleted.</summary>
    public bool IsDeleted => LifecycleState == OpenEhrTerms.LifecycleDeleted;
}
