// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// Deletes the tags of one target that have a key: ITS-REST <c>DELETE /ehr/{ehr_id}/composition/{uid_based_id}/tags/{key}</c>
/// and <c>DELETE /ehr/{ehr_id}/ehr_status/{uid_based_id}/tags/{key}</c>. Every tag with that key goes, whatever its target
/// path, and only on that target. The target is read as <see cref="GetItemTagsQuery"/> reads it, and the key is compared as
/// given (ordinal, nothing trimmed): a key no tag has is not found.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="EhrId">The EHR.</param>
/// <param name="Kind">The route's kind: a composition or the EHR_STATUS.</param>
/// <param name="UidBasedId">The <c>uid_based_id</c> path segment.</param>
/// <param name="Key">The tag key.</param>
public sealed record DeleteItemTagCommand(TenantId TenantId, Guid EhrId, VersionedObjectKind Kind, string UidBasedId, string Key)
    : IRequest<OpenEhrResult<ItemTagsDeleted>>;
