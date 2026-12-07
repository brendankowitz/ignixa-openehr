// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>Gets a contribution of an EHR.</summary>
public sealed record GetContributionQuery(TenantId TenantId, Guid EhrId, Guid ContributionUid)
    : IRequest<OpenEhrResult<ContributionView>>;