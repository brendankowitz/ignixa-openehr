// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Gets an ORIGINAL_VERSION of a versioned object (identified as in <see cref="GetVersionedObjectQuery"/>): the one with
/// <paramref name="VersionUid"/>, the one current at <paramref name="AtTime"/>, or the latest when both are null (both set
/// is invalid).
/// </summary>
public sealed record GetVersionQuery(
    TenantId TenantId,
    Guid EhrId,
    VersionedObjectKind Kind,
    Guid? Uid,
    ObjectVersionId? VersionUid,
    DateTimeOffset? AtTime) : IRequest<OpenEhrResult<VersionView>>;