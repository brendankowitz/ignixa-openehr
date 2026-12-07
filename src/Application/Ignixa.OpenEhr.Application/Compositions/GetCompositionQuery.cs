// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Gets a composition version (<c>GET /ehr/{ehr_id}/composition/{uid_based_id}</c>). <paramref name="UidBasedId"/> is an
/// OBJECT_VERSION_ID (that exact version) or a versioned object id: a GUID, or a HIER_OBJECT_ID whose root is a GUID
/// (the latest version, or the one current at <paramref name="VersionAtTime"/>). A deleted version is a success with
/// <see cref="VersionView.IsDeleted"/> set.
/// </summary>
public sealed record GetCompositionQuery(TenantId TenantId, Guid EhrId, string UidBasedId, DateTimeOffset? VersionAtTime)
    : IRequest<OpenEhrResult<VersionView>>;