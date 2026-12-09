// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>Gets an EHR with its latest EHR_STATUS.</summary>
public sealed record GetEhrQuery(TenantId TenantId, Guid EhrId) : IRequest<OpenEhrResult<EhrView>>;