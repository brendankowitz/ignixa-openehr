// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// Gets the tags of one target: ITS-REST <c>GET /ehr/{ehr_id}/composition/{uid_based_id}/tags</c> and
/// <c>GET /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags</c>. <paramref name="UidBasedId"/> is read as the composition GET
/// reads it: a version uid (the tags of that VERSION) or a versioned object uid (the tags of the VERSIONED_OBJECT
/// container, not of any version). Empty when the target has none.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="EhrId">The EHR.</param>
/// <param name="Kind">The route's kind: a composition or the EHR_STATUS.</param>
/// <param name="UidBasedId">The <c>uid_based_id</c> path segment.</param>
public sealed record GetItemTagsQuery(TenantId TenantId, Guid EhrId, VersionedObjectKind Kind, string UidBasedId)
    : IRequest<OpenEhrResult<IReadOnlyList<ItemTagView>>>;
