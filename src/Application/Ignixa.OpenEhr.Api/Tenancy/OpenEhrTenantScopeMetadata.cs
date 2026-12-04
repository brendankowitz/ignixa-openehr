// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>
/// Endpoint metadata marking an endpoint as tenant-scoped: <see cref="OpenEhrTenantResolutionMiddleware"/> resolves the
/// request's tenant before it runs.
/// </summary>
/// <param name="RouteQualified">
/// True when the route carries the tenant (<c>/tenant/{tenantId}/...</c>); the tenant is then taken from the route and its
/// absence is a programmer error. False for the unqualified single-tenant route, where route values are ignored and the
/// registry's single tenant is used.
/// </param>
public sealed record OpenEhrTenantScopeMetadata(bool RouteQualified);
