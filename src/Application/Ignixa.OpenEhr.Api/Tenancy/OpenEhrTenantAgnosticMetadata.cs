// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>
/// Endpoint metadata that opts an endpoint out of tenant resolution even though its group is tenant-scoped.
/// <see cref="OpenEhrTenantResolutionMiddleware"/> honours it before it looks at <see cref="OpenEhrTenantScopeMetadata"/>.
/// Used for the anonymous <c>OPTIONS /</c>, which must answer identically for every route-valid tenant id so that it
/// never reveals whether a tenant exists.
/// </summary>
public sealed class OpenEhrTenantAgnosticMetadata
{
}
