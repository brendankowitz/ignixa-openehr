// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Authorization;

namespace Ignixa.OpenEhr.Api.Authorization;

/// <summary>
/// Requires that the caller's tenant claim names the tenant of a tenant-qualified route. It is evaluated by
/// <see cref="OpenEhrTenantAccessHandler"/>.
/// </summary>
public sealed class OpenEhrTenantAccessRequirement : IAuthorizationRequirement;
