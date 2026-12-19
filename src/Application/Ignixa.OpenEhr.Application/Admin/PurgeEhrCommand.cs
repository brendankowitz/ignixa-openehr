// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Medino;

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// Physically deletes the EHR <paramref name="EhrId"/> and everything of it, leaving a tombstone (ITS-REST Admin API,
/// <c>DELETE /admin/ehr/{ehr_id}</c>). An admin request: the Api authorises it (tenant access and its admin policy) and
/// supplies <paramref name="ActorId"/>, the authenticated principal's stable id, never an anonymous one.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="EhrId">The EHR.</param>
/// <param name="ActorId">The authenticated actor the tombstone names (<see cref="PurgeAudit.IsValidActorId"/>).</param>
/// <param name="Reason">Why the EHR is deleted.</param>
public sealed record PurgeEhrCommand(TenantId TenantId, Guid EhrId, string ActorId, PurgeReason Reason)
    : IRequest<OpenEhrResult<PurgeView>>;
