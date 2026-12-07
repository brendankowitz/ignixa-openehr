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
/// takes ownership of <paramref name="Composition"/> and sets its <c>uid</c> to the version uid.
/// </summary>
public sealed record CreateCompositionCommand(TenantId TenantId, Guid EhrId, Composition Composition, AuditInput Audit)
    : IRequest<OpenEhrResult<VersionView>>;