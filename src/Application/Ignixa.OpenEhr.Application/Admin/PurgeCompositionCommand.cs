// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Medino;

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// Physically deletes one composition of the EHR <paramref name="EhrId"/> with its whole history, leaving a tombstone
/// (<c>DELETE /admin/ehr/{ehr_id}/composition/{versioned_object_uid}</c>, a documented extension of the ITS-REST Admin
/// API). <paramref name="VersionedObjectUid"/> is the route text, a hyphenated UUID (<c>D</c> form, either letter case)
/// as on the composition routes; the handler parses it. An admin request, authorised and attributed as
/// <see cref="PurgeEhrCommand"/> is.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="EhrId">The EHR the composition belongs to.</param>
/// <param name="VersionedObjectUid">The composition's versioned object uid, as text.</param>
/// <param name="ActorId">The authenticated actor the tombstone names (<see cref="PurgeAudit.IsValidActorId"/>).</param>
/// <param name="Reason">Why the composition is deleted.</param>
public sealed record PurgeCompositionCommand(
    TenantId TenantId, Guid EhrId, string VersionedObjectUid, string ActorId, PurgeReason Reason)
    : IRequest<OpenEhrResult<PurgeView>>;
