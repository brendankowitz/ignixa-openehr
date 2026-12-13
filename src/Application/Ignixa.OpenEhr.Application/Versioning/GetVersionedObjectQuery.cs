// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Gets a VERSIONED_COMPOSITION (<paramref name="Uid"/> required) or the EHR's VERSIONED_EHR_STATUS (<paramref name="Uid"/>
/// null, or the status object's uid).
/// </summary>
public sealed record GetVersionedObjectQuery(TenantId TenantId, Guid EhrId, VersionedObjectKind Kind, Guid? Uid)
    : IRequest<OpenEhrResult<VersionedObjectView>>;