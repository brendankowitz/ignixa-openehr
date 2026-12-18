// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// Replaces the tags of one target: ITS-REST <c>PUT /ehr/{ehr_id}/composition/{uid_based_id}/tags</c> and
/// <c>PUT /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags</c>. The target is read as <see cref="GetItemTagsQuery"/> reads it.
/// <paramref name="Tags"/> is the target's whole new list (an empty list removes every tag); the answer is the stored list.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="EhrId">The EHR.</param>
/// <param name="Kind">The route's kind: a composition or the EHR_STATUS.</param>
/// <param name="UidBasedId">The <c>uid_based_id</c> path segment.</param>
/// <param name="Tags">The new list, as the body gave it.</param>
public sealed record SetItemTagsCommand(
    TenantId TenantId, Guid EhrId, VersionedObjectKind Kind, string UidBasedId, IReadOnlyList<ItemTagInput> Tags)
    : IRequest<OpenEhrResult<IReadOnlyList<ItemTagView>>>;
