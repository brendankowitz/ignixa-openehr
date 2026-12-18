// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// Lists the tags of every target in an EHR: ITS-REST <c>GET /ehr/{ehr_id}/tags</c>, for the VERSIONs and VERSIONED_OBJECTs
/// of its compositions and EHR_STATUS alike, filtered by <c>tag_key</c>, <c>tag_value</c> and <c>tag_target_path</c>. Each
/// filter is exact (ordinal); null or empty means absent. Empty when none match.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="EhrId">The EHR.</param>
/// <param name="Key">The <c>tag_key</c> parameter.</param>
/// <param name="Value">The <c>tag_value</c> parameter.</param>
/// <param name="TargetPath">The <c>tag_target_path</c> parameter.</param>
public sealed record ListEhrItemTagsQuery(TenantId TenantId, Guid EhrId, string? Key, string? Value, string? TargetPath)
    : IRequest<OpenEhrResult<IReadOnlyList<ItemTagView>>>;
