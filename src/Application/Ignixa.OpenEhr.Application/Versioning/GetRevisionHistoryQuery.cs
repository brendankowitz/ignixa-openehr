// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Gets the REVISION_HISTORY of a versioned object (identified as in <see cref="GetVersionedObjectQuery"/>): one item
/// per version, ascending, each with the version's commit audit.
/// </summary>
public sealed record GetRevisionHistoryQuery(TenantId TenantId, Guid EhrId, VersionedObjectKind Kind, Guid? Uid)
    : IRequest<OpenEhrResult<RevisionHistory>>;