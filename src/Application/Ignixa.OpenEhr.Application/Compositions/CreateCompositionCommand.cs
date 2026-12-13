// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Creates a composition (<c>POST /ehr/{ehr_id}/composition</c>) as version 1 of a new versioned object. The handler
/// commits its own copy of <paramref name="Composition"/> with <c>uid</c> set to the version uid. The caller's object
/// is not changed; the committed content is <see cref="VersionView.Data"/>.
/// </summary>
public sealed record CreateCompositionCommand(TenantId TenantId, Guid EhrId, Composition Composition, AuditInput Audit)
    : IRequest<OpenEhrResult<VersionView>>;