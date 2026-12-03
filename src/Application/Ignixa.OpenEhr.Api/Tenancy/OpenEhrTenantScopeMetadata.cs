// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Tenancy;

/// <summary>
/// Endpoint metadata marking an endpoint as tenant-scoped: <see cref="OpenEhrTenantResolutionMiddleware"/> resolves the
/// request's tenant before it runs.
/// </summary>
public sealed record OpenEhrTenantScopeMetadata;
