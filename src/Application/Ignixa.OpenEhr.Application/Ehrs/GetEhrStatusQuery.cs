// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>
/// Gets a version of an EHR's EHR_STATUS: the one with <paramref name="VersionUid"/>, the one current at
/// <paramref name="AtTime"/>, or the latest when both are null (both set is invalid).
/// </summary>
public sealed record GetEhrStatusQuery(TenantId TenantId, Guid EhrId, ObjectVersionId? VersionUid, DateTimeOffset? AtTime)
    : IRequest<OpenEhrResult<VersionView>>;